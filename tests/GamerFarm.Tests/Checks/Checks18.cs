using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── 1.8.1: a listing never waits behind pricing ──
internal static void Block251() {
	string selSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Seller.cs"));
	Check("market share: the price asked right before a listing has 15 of the hour's requests kept for it, and the seller asks every one that way",
		(GamerFarm.PriceBook.ListingReserve == 15) && (selSrc.Split("await MarketQuotes.FetchAsync(").Length == 2) && selSrc.Contains("PriceBook.ForListing.Value = true", StringComparison.Ordinal));
	Check("logon: Steam being down (maintenance or an outage) is a warning, not 'needs you'",
		File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Bot.cs")).Contains("EResult.ServiceUnavailable or EResult.Busy", StringComparison.Ordinal));
}

// ── 1.8.1: how long pricing still takes ──
internal static void Block252() {
	Check("pricing: the time left comes from games and own lookups, not one request an item (503 items read 'about 208 min' for under an hour)",
		(GamerFarm.PriceBook.ResumesAt != null) || (GamerFarm.Core.SpareRun.PricingLine(503, 40).ToEnglish() == "still pricing 503 item(s) - about 40 min"));
}

// ── 1.8.5: a listing already at Steam's least (0.03, you get 0.01) under the minimum sale comes down for gems ──
internal static void Block253() {
	string s185 = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Seller.cs"));
	Check("step down: a listing that can't go a cent lower and pays under 'Only sell if you get at least' (or less than its gems) comes down, so the next look turns it into gems",
		s185.Contains("(SpareListings.StepTo(ours, quote.Price, floorPct, dump) == null)", StringComparison.Ordinal)
		&& s185.Contains("(ReceiveFor(ours) < SpareRules.From(bot.Cfg).MinSaleCents)", StringComparison.Ordinal)
		&& (GamerFarm.Core.Seller.ReceiveFor(3) == 1));
}

// ── 1.8.4: back up by itself after a crash, a power cut or a reboot - said once it's running again ──
internal static void Block254() {
	DateTime rsNow = new(2026, 10, 20, 20, 0, 0, DateTimeKind.Utc);
	var crashed = GamerFarm.Core.RunState.Read($"running {rsNow.AddMinutes(-7).Ticks}");
	Check("run state: a run that never closed is said when it's back, with how long ago it was last seen running",
		crashed is { System: false } && (GamerFarm.Core.RunState.Line(crashed, rsNow, 3)?.ToEnglish() is { } l1)
		&& l1.Contains("unexpected stop", StringComparison.Ordinal) && l1.Contains("7m ago", StringComparison.Ordinal) && l1.Contains("3 account(s)", StringComparison.Ordinal));
	Check("run state: closed on purpose or by an update - nothing said; the machine stopping it - said; the first run - nothing",
		(GamerFarm.Core.RunState.Read("stopped you") == null) && (GamerFarm.Core.RunState.Read("stopped update") == null)
		&& GamerFarm.Core.RunState.Read("stopped system") is { System: true } && (GamerFarm.Core.RunState.Line(GamerFarm.Core.RunState.Read("stopped system"), rsNow, 1)?.ToEnglish() ?? "").Contains("machine shut it down", StringComparison.Ordinal)
		&& (GamerFarm.Core.RunState.Read(null) == null) && (GamerFarm.Core.RunState.Read("") == null) && (GamerFarm.Core.RunState.Line(null, rsNow, 3) == null)
		&& GamerFarm.Core.RunState.Read("running garbage") is { LastSeen: null, System: false });
	string rsProgram = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Program.cs"));
	string rsUpdate = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "SelfUpdate.cs"));
	Check("run state: marked running at start, closed on the way out, SIGTERM counts as the system, an update's restart as an update",
		rsProgram.Contains("GamerFarm.Core.RunState.Begin(startedAt)", StringComparison.Ordinal) && rsProgram.Contains("GamerFarm.Core.RunState.End();", StringComparison.Ordinal)
		&& rsProgram.Contains("GamerFarm.Core.RunState.Why = \"system\";", StringComparison.Ordinal) && rsUpdate.Contains("RunState.Why = \"update\";", StringComparison.Ordinal));
}

// ── 1.8.3: what the profile shows is never sold, turned into gems or swapped ──
internal static void Block255() {
	string psEquipped = """{"response":{"profile_background":{"communityitemid":"38716211394","appid":595340},"mini_profile_background":{},"avatar_frame":{"communityitemid":"555"},"animated_avatar":{}}}""";
	string psPage = "<script>g_rgProfileData = {\"steamid\":\"1\"};</script><a href=\"https://steamcommunity.com/id/x/inventory/#753_6_38717999587\">hat</a><a href=\"inventory/#730_2_999\">skin</a>";
	var psShown = GamerFarm.Core.ProfileShown.Parse(psEquipped, psPage);
	Check("profile: the equipped background and frame, and a showcase's Steam item, are what it shows - a CS2 skin isn't a Steam item",
		psShown is { Count: 3 } && psShown.Contains(38716211394UL) && psShown.Contains(555UL) && psShown.Contains(38717999587UL), psShown == null ? "null" : string.Join(",", psShown));
	Check("profile: an answer that isn't Steam's - nothing known, so nothing is touched",
		(GamerFarm.Core.ProfileShown.Parse(null, psPage) == null) && (GamerFarm.Core.ProfileShown.Parse(psEquipped, "<html>sign in</html>") == null)
		&& (GamerFarm.Core.ProfileShown.Parse("{}", psPage) == null));
	string psSpareSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Spare.cs"));
	string psRunSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "SpareRun.cs"));
	string psSwapSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "CardExchange.Sync.cs"));
	Check("profile: spare items keeps what's shown, a look that can't read the profile does nothing, and swaps leave shown cards out",
		psSpareSrc.Contains("if (input.Shown.Contains(item.AssetId)) {", StringComparison.Ordinal)
		&& psRunSrc.Contains("\"Steam wouldn't say what's on its profile - try again in a while\"", StringComparison.Ordinal)
		&& psSwapSrc.Contains(".. Reserved(bot.Name, bot.SteamId, now), .. shown];", StringComparison.Ordinal));
}

// ── 1.8.1: the inventory value leaves room for selling ──
internal static void Block256() {
	string ivSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "InventoryValue.cs"));
	Check("market share: the inventory value and set finder get half the hour's market requests (180 of 360), selling the rest",
		(GamerFarm.PriceBook.BackgroundShare == GamerFarm.PriceBook.DefaultHourCap / 2) && ivSrc.Contains("PriceBook.Background.Value = true", StringComparison.Ordinal)
		&& ivSrc.Contains("PriceBook.Background.Value = false", StringComparison.Ordinal), $"{GamerFarm.PriceBook.BackgroundShare}");
}

// ── 1.8.1: packs it made open at once, gems counted right, one message a look ──
// From a live look on the main account: a pack made to level a badge was held for 7 days as "new"; a 'spare do' and the
// timed look ran at the same moment on the same items, so one found an item the other had just turned into gems and said
// "no answer"; every item was its own Telegram message; and an opened pack said "set to always open".
internal static async Task Block257Async() {
	string pmRealRoot = GamerFarm.Config.ConfigStore.Root;
	string pmRoot = Path.Combine(Path.GetTempPath(), "nf-packsmade-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(pmRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(pmRoot);
	bool pmWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	var pmHeard = new List<(GamerFarm.Topic Topic, string Source, string Text)>();
	Action<GamerFarm.Topic, string, string> pmOnHeard = (topic, src, text) => { lock (pmHeard) { pmHeard.Add((topic, src, text)); } };
	GamerFarm.Log.Published += pmOnHeard;
	int pmPopups = 0;
	Action<GamerFarm.NotifyKind, string, string>? pmWasNotify = GamerFarm.Log.Notify;
	GamerFarm.Log.Notify = (_, _, _) => Interlocked.Increment(ref pmPopups);

	try {
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		DateTime pmNow = DateTime.UtcNow;
		DateTime pmLocal = DateTime.Now;
		const uint PmGame = 603750;
		GamerFarm.Core.SpareItem PmPack(ulong id) => new(id, PmGame, GamerFarm.Core.SpareKind.BoosterPack, $"{PmGame}-Arcane Raise Booster Pack", "- Arcane Raise - Booster Pack", true, true);
		GamerFarm.Core.SpareItem PmCard(ulong id, string name = "Scout") => new(id, 440, GamerFarm.Core.SpareKind.Card, $"440-{name}", name, true, true, 1, 2, 0);

		// ── a pack it made isn't "new"
		var justMade = GamerFarm.Core.Spare.PlanPacks([PmPack(900), PmPack(901)], 2, 7, [], _ => pmNow, new HashSet<ulong>(), _ => null, 24, pmNow,
			madeHere: new HashSet<ulong> { 900 });
		Check("packs made: a pack gamer.farm made itself is opened at once - \"leave new packs alone\" is for packs that came in other ways",
			justMade.Single(static p => p.Pack.AssetId == 900).Open && !justMade.Single(static p => p.Pack.AssetId == 901).Open
			&& justMade.Single(static p => p.Pack.AssetId == 901).Why.ToEnglish().Contains("within the last 7", StringComparison.Ordinal));
		var ownPlan = GamerFarm.Core.Spare.PlanPacks([PmPack(902)], 0, 7, [], _ => pmNow, new HashSet<ulong>(), _ => null, 24, pmNow, own: new HashSet<ulong> { 902 });
		Check("packs made: one automatic made to level a badge is opened whatever \"Open booster packs\" says, and says so plainly",
			ownPlan.Single() is { Open: true } own && own.Why.ToEnglish().StartsWith("made to level the", StringComparison.Ordinal), ownPlan.Single().Why.ToEnglish());
		var ownBusy = GamerFarm.Core.Spare.PlanPacks([PmPack(903)], 2, 7, [], _ => pmNow, new HashSet<ulong> { 903 }, _ => null, 24, pmNow, own: new HashSet<ulong> { 903 });
		Check("packs made: one in a trade offer is still left alone", !ownBusy.Single().Open);

		// ── every pack made here is written down, found in the inventory, kept a month
		var madeMem = new GamerFarm.Modules.BoosterPick.Memory();
		madeMem.AddMade(new GamerFarm.Modules.BoosterPick.OwnPack(PmGame, "- Arcane Raise -", 0, 600, pmNow));
		madeMem.AddMade(new GamerFarm.Modules.BoosterPick.OwnPack(PmGame, "- Arcane Raise -", 950, 0, pmNow.AddDays(-40)));
		bool madeFound = madeMem.Locate([(PmGame.ToString(System.Globalization.CultureInfo.InvariantCulture), 500), (PmGame.ToString(System.Globalization.CultureInfo.InvariantCulture), 700)]);
		Check("packs made: a pack made without an id gets one once the inventory shows it; one made over a month ago is forgotten",
			madeFound && madeMem.MadeIds().SetEquals([700]), string.Join(",", madeMem.MadeIds()));

		// Made by the 'booster <account> <appIDs>' command: written down - and with automatic on, it's automatic's own to open.
		var autoCfg = new GamerFarm.Config.BotConfig();
		autoCfg.BoosterMake = GamerFarm.Modules.BoosterPick.Auto;
		var autoBot = new GamerFarm.Core.Bot("pm-auto", autoCfg);
		GamerFarm.Modules.Boosters.Remember(autoBot, PmGame, "- Arcane Raise -", 28411, 0, 5);
		var autoBack = GamerFarm.Modules.BoosterPick.Memory.Load("pm-auto");
		var pickCfg = new GamerFarm.Config.BotConfig();
		pickCfg.BoosterMake = GamerFarm.Modules.BoosterPick.Pick;
		var pickBot = new GamerFarm.Core.Bot("pm-pick", pickCfg);
		GamerFarm.Modules.Boosters.Remember(pickBot, PmGame, "- Arcane Raise -", 28412, 0, 5);
		var pickBack = GamerFarm.Modules.BoosterPick.Memory.Load("pm-pick");
		Check("packs made: a pack the booster command made is written down; under automatic it's automatic's own to open, and its game isn't made again today",
			autoBack.MadeIds().SetEquals([28411]) && autoBack.Ids().SetEquals([28411]) && autoBack.Made.ContainsKey(PmGame)
			&& pickBack.MadeIds().SetEquals([28412]) && (pickBack.CountOwed() == 0));
		await autoBot.DisposeAsync();
		await pickBot.DisposeAsync();

		// ── what an opened pack says
		var openFake = new FakeSpareSteam();
		var openDecisions = new List<GamerFarm.Core.Spare.PackDecision> {
			new(PmPack(910), true, new GamerFarm.Core.Said("set to always open")),
			new(PmPack(911), true, new GamerFarm.Core.Said("made to level the {0} badge", "- Arcane Raise -"))
		};
		long openSeq = GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		lock (pmHeard) { pmHeard.Clear(); }
		int openPopups = pmPopups;
		int openedTwo = await GamerFarm.Core.SpareRun.OpenAsync(openDecisions, openFake, "pm-open", 5, CancellationToken.None,
			held: game => game == PmGame ? new HashSet<string> { "Fake Card A" } : []);
		var openLines = GamerFarm.Log.Since(openSeq).Where(static e => e.Level == "GOOD").Select(static e => e.Said.ToEnglish()).ToList();
		Check("opened packs: the line says what came out and how many are new for the badge (foils left out; a second pack of the game counts the first's) - never \"set to always open\"",
			(openedTwo == 2) && (openLines.Count == 2) && openLines.All(static l => !l.Contains("always open", StringComparison.Ordinal))
			&& openLines[0].EndsWith("(1 new)", StringComparison.Ordinal) && openLines[1].EndsWith("(none new)", StringComparison.Ordinal),
			string.Join(" | ", openLines));
		var openWhy = GamerFarm.Log.Since(openSeq).Where(static e => e.Level == "DEBUG").Select(static e => e.Said.ToEnglish()).ToList();
		Check("opened packs: why each was opened is a debug line - made to level the game's badge for the one it made",
			(openWhy.Count(static l => l.StartsWith("why it opened", StringComparison.Ordinal)) == 2)
			&& (openWhy.Count(static l => l.Contains("made to level the - Arcane Raise - badge", StringComparison.Ordinal)) == 1)
			&& openLines.All(static l => !l.Contains("made to level", StringComparison.Ordinal)), string.Join(" | ", openWhy));
		List<string> openNotes;
		lock (pmHeard) { openNotes = [.. pmHeard.Where(static h => h.Topic == GamerFarm.Topic.Items).Select(static h => h.Text)]; }
		Check("opened packs: two packs are one message and one pop-up, not one each",
			(openNotes.Count == 1) && openNotes[0].Contains("opened 2 pack(s)", StringComparison.Ordinal) && openNotes[0].Contains("Fake Card A", StringComparison.Ordinal)
			&& (pmPopups - openPopups == 1), string.Join(" || ", openNotes));

		// ── one message a look
		GamerFarm.Core.SpareDecision PmGems(ulong id, int gems = 80) => new(PmCard(id, "Card" + id), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("g"), 5, gems);
		var lookLedger = GamerFarm.Core.SpareLedger.Load("pm-look");
		lookLedger.Approved = true;
		lock (pmHeard) { pmHeard.Clear(); }
		int lookPopups = pmPopups;
		var lookDone = await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([.. Enumerable.Range(1, 14).Select(i => PmGems((ulong) i))]),
			new GamerFarm.Core.SpareRules { On = true, PerRun = 20, DailyItems = 50, DailyValueCents = 10_000 }, lookLedger, new FakeSpareSteam(), "pm-look", () => pmLocal, CancellationToken.None);
		List<string> lookNotes;
		lock (pmHeard) { lookNotes = [.. pmHeard.Where(static h => h.Topic == GamerFarm.Topic.Items).Select(static h => h.Text)]; }
		Check("one message a look: 14 items into gems are ONE Discord/Telegram message and one pop-up - the log keeps a line each",
			(lookDone.GemItems == 14) && (lookNotes.Count == 1) && lookNotes[0].Contains("14 item(s) into 1,120 gems", StringComparison.Ordinal)
			&& lookNotes[0].Contains("...and 4 more", StringComparison.Ordinal) && (pmPopups - lookPopups == 1), string.Join(" || ", lookNotes));

		// ── a grind with no clear yes: the inventory says whether it went through
		var unclearLedger = GamerFarm.Core.SpareLedger.Load("pm-unclear");
		unclearLedger.Approved = true;
		var unclear = new UnclearGrindSteam { WentThrough = true };
		var unclearDone = await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([PmGems(21), PmGems(22)]),
			new GamerFarm.Core.SpareRules { On = true, PerRun = 20, DailyItems = 50, DailyValueCents = 10_000 }, unclearLedger, unclear, "pm-unclear", () => pmLocal, CancellationToken.None);
		Check("unclear answer: no answer, but the item is gone and the gems are in - it's done, counted and told",
			(unclearDone.GemItems == 2) && (unclearDone.Gems == 160) && (unclearLedger.DoneItems == 2) && (unclearDone.Stopped == null) && (unclear.Checked == 1),
			$"{unclearDone.GemItems} {unclearDone.Gems} {unclearLedger.DoneItems} {unclearDone.Stopped?.ToEnglish()}");
		var refusedLedger = GamerFarm.Core.SpareLedger.Load("pm-refused");
		refusedLedger.Approved = true;
		var notThrough = new UnclearGrindSteam { WentThrough = false };
		var refusedDone = await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([PmGems(31), PmGems(32)]),
			new GamerFarm.Core.SpareRules { On = true, PerRun = 20, DailyItems = 50, DailyValueCents = 10_000 }, refusedLedger, notThrough, "pm-refused", () => pmLocal, CancellationToken.None);
		Check("unclear answer: the item still there (or the gems not in) - a failure, and it never counts against today's limit",
			(refusedDone.GemItems == 0) && (refusedLedger.DoneItems == 0) && (refusedLedger.DoneCents == 0) && (refusedDone.Stopped != null), $"{refusedLedger.DoneItems}");
		var said42 = GamerFarm.Core.SteamGems.ParseGrind("""{"success":42,"message":"The item you selected has expired or no longer exists."}""");
		Check("unclear answer: Steam's own words come through, not \"no answer\"", !said42.Ok && (said42.Why?.Contains("no longer exists", StringComparison.Ordinal) == true), said42.Why ?? "");

		// ── one look at a time on an account
		IDisposable? firstLook = GamerFarm.Core.SpareRun.Acting("pm-one");
		IDisposable? secondLook = GamerFarm.Core.SpareRun.Acting("PM-ONE");
		IDisposable? otherAccount = GamerFarm.Core.SpareRun.Acting("pm-two");
		firstLook?.Dispose();
		IDisposable? afterFirst = GamerFarm.Core.SpareRun.Acting("pm-one");
		Check("one look at a time: a 'spare do' and the timed look never work on the same account at once - each account on its own",
			(firstLook != null) && (secondLook == null) && (otherAccount != null) && (afterFirst != null));
		otherAccount?.Dispose();
		afterFirst?.Dispose();

		// ── what a look that acted answers: what it did, not the plan's list again
		var answerLook = new GamerFarm.Core.SpareRun.Look(new GamerFarm.Core.SparePlan([PmGems(41, 100), PmGems(42, 100)]), 1, [], new HashSet<ulong>(), lookLedger,
			new GamerFarm.Core.SpareRules { On = true, PerRun = 20, DailyItems = 50 });
		string acted = GamerFarm.Core.SpareRun.Answer("pm-look", answerLook, new GamerFarm.Core.SpareRun.Done(14, 1080, 0, null, null), []);
		Check("the answer after a look says what it did - \"done - 14 item(s) into 1,080 gems\" - never the items again as \"next it would do\"",
			acted.Contains("done - 14 item(s) into 1,080 gems", StringComparison.Ordinal) && !acted.Contains("it would do", StringComparison.Ordinal)
			&& !acted.Contains("Card41", StringComparison.Ordinal), acted);
		Check("the timed look's debug line is one line", !GamerFarm.Core.SpareRun.OneLine("a\n  b\r\n    c   d").Contains('\n')
			&& (GamerFarm.Core.SpareRun.OneLine("a\n  b\r\n    c   d") == "a · b · c d"), GamerFarm.Core.SpareRun.OneLine("a\n  b\r\n    c   d"));

		Check("packs made: \"Leave new packs alone\" says packs gamer.farm made itself aren't held back",
			GamerFarm.Config.Settings.FindBot("BoosterOpenNewDays")!.Tooltip.Contains("gamer.farm made itself", StringComparison.Ordinal));
	} finally {
		GamerFarm.Log.Published -= pmOnHeard;
		GamerFarm.Log.Notify = pmWasNotify;
		GamerFarm.Log.Suppressed = pmWasSuppressed;
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.UseRoot(pmRealRoot);

		TestTemp.Gone(pmRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.1: shorter log lines, repeats stacked ──
internal static void Block258() {
	string LsSrc(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	GamerFarm.Log.Entry LsLine(string source, GamerFarm.Core.Said said, string level = "INFO", string? kind = null) =>
		new(0, DateTime.Now, level, source, said, kind);
	GamerFarm.Core.Said LsGems(string item, int gems) => new(GamerFarm.Core.LogStack.GemsLine, item, "Some Game", gems);

	// ── stacking: one row for a run of the same kind from one account
	var lsRows = new List<GamerFarm.Core.LogStack.Row>();
	GamerFarm.Core.LogStack.Add(lsRows, LsLine("new", LsGems("Metro", 80), "GOOD"));
	GamerFarm.Core.LogStack.Add(lsRows, LsLine("new", new GamerFarm.Core.Said("turning {0} ({1}) into gems - {2}", "Ruins", "Undertale", "why"), "DEBUG"));
	GamerFarm.Core.LogStack.Add(lsRows, LsLine("new", LsGems("Ruins", 80), "GOOD"));
	GamerFarm.Core.LogStack.Add(lsRows, LsLine("new", LsGems("Lucy", 60), "GOOD"));
	Check("stacked log: items into gems in a row from one account are one row, its DEBUG reasons tucked inside",
		(lsRows.Count == 1) && lsRows[0].Stacked && (lsRows[0].Entries.Count == 4) && (lsRows[0].Lines.Count() == 3));
	Check("stacked log: the row adds them up - \"turned 3 items into 220 gems\"",
		lsRows[0].Summary.ToEnglish() == "turned 3 items into 220 gems", lsRows[0].Summary.ToEnglish());
	Check("stacked log: closed, the row is one line with a marker to open it; opened, each line under it",
		(GamerFarm.Core.LogStack.Shown(lsRows).Count() == 1) && lsRows[0].Header.StartsWith("▸ turned 3 items", StringComparison.Ordinal)
		&& ((lsRows[0].Open = true) && (GamerFarm.Core.LogStack.Shown(lsRows).Count() == 5) && GamerFarm.Core.LogStack.Shown(lsRows).Skip(1).All(static r => r.Depth == 1))
		&& lsRows[0].Header.StartsWith("▾", StringComparison.Ordinal), lsRows[0].Header);

	var lsOther = new List<GamerFarm.Core.LogStack.Row>();
	GamerFarm.Core.LogStack.Add(lsOther, LsLine("new", LsGems("Metro", 80), "GOOD"));
	GamerFarm.Core.LogStack.Add(lsOther, LsLine("old", LsGems("Scout", 100), "GOOD"));
	GamerFarm.Core.LogStack.Add(lsOther, LsLine("new", LsGems("Lucy", 60), "GOOD"));
	GamerFarm.Core.LogStack.Add(lsOther, LsLine("new", new GamerFarm.Core.Said("signed out")));
	GamerFarm.Core.LogStack.Add(lsOther, LsLine("new", LsGems("Camo", 100), "GOOD"));
	Check("stacked log: never across accounts, and any other line in between ends the stack",
		(lsOther.Count == 5) && lsOther.All(static r => !r.Stacked) && (GamerFarm.Core.LogStack.Shown(lsOther).Count() == 5));

	var lsBeat = new List<GamerFarm.Core.LogStack.Row>();
	foreach (string left in new[] { "38m left", "28m left", "18m left", "8m left" }) {
		GamerFarm.Core.LogStack.Add(lsBeat, LsLine("new", new GamerFarm.Core.Said("{0}", $"playing Counter-Strike 2 · {left} · 2h10m today"), kind: GamerFarm.Core.LogStack.Heartbeat));
	}

	Check("stacked log: the status every 10 minutes is one row that updates in place - the newest line, and how many",
		(lsBeat.Count == 1) && (lsBeat[0].Summary.ToEnglish() == "playing Counter-Strike 2 · 8m left · 2h10m today")
		&& lsBeat[0].Header.StartsWith("▸ ×4 playing", StringComparison.Ordinal), lsBeat[0].Header);

	var lsUpdate = new List<GamerFarm.Core.LogStack.Row>();
	GamerFarm.Core.LogStack.Add(lsUpdate, LsLine("gamer.farm", new GamerFarm.Core.Said("update in {0}s", 30)));
	GamerFarm.Core.LogStack.Add(lsUpdate, LsLine("gamer.farm", new GamerFarm.Core.Said("update · signing out {0} {1}/{2}", "new", 1, 3), "GOOD"));
	GamerFarm.Core.LogStack.Add(lsUpdate, LsLine("gamer.farm", new GamerFarm.Core.Said("update in {0}s", 20)));
	GamerFarm.Core.LogStack.Add(lsUpdate, LsLine("gamer.farm", new GamerFarm.Core.Said("commented on {0} and credited ({1}/{2} today)", "x", 1, 10), "GOOD"));
	Check("stacked log: an update's countdown and sign-outs are one row; a comment after it is a row of its own",
		(lsUpdate.Count == 2) && lsUpdate[0].Stacked && (lsUpdate[0].Lines.Count() == 3) && !lsUpdate[1].Stacked);
	Check("stacked log: a line alone of its kind shows as itself, with no marker",
		GamerFarm.Core.LogStack.Shown(lsUpdate).Last() is { Head: false, Depth: 0 } one && (one.Entry.Said.ToEnglish() == "commented on x and credited (1/10 today)"));
	Check("stacked log: the dashboard is told each line's kind and gems, and stacks the same way",
		(GamerFarm.Core.LogStack.KindOf(LsLine("new", LsGems("Metro", 80))) == "gems") && (GamerFarm.Core.LogStack.ValueOf(LsGems("Metro", 80)) == 80)
		&& (GamerFarm.Core.LogStack.KindOf(LsLine("new", new GamerFarm.Core.Said("signed in"))) == null)
		&& LsSrc("Web/WebHost.cs").Contains("Kind = LogStack.KindOf(e),", StringComparison.Ordinal)
		&& LsSrc("wwwroot/app.js").Contains("stackLog(rows).map((g) => logGroupHtml(g, q))", StringComparison.Ordinal)
		&& LsSrc("Windows/MainWindow.cs").Contains("Core.LogStack.Add(_rows, entry);", StringComparison.Ordinal));
	Check("stacked log: the heartbeat is written as a status line that stacks, with no \"still\" or \"now\" in front",
		LsSrc("Modules/Heartbeat.cs").Contains("Said line = status.Line();", StringComparison.Ordinal) && LsSrc("Modules/Heartbeat.cs").Contains("Log.Status(line, Bot.Name);", StringComparison.Ordinal)
		&& !LsSrc("Modules/Heartbeat.cs").Contains("\"still {0}\"", StringComparison.Ordinal));

	// ── the shorter lines themselves
	var lsMetro = new GamerFarm.Core.SpareItem(1, 999981, GamerFarm.Core.SpareKind.Background, "999981-Metro", "Metro", true, true);
	string lsGemsLine = GamerFarm.Core.SpareRun.GemsSaid(lsMetro, 80).ToEnglish();
	Check("short lines: an item into gems is the item and its gems - why is a DEBUG line",
		lsGemsLine.StartsWith("Metro (", StringComparison.Ordinal) && lsGemsLine.EndsWith(") → 80 gems", StringComparison.Ordinal) && !lsGemsLine.Contains(" - ", StringComparison.Ordinal)
		&& LsSrc("Core/SpareRun.cs").Contains("Log.Debug(new Said(\"turning {0} ({1}) into gems - {2}\"", StringComparison.Ordinal), lsGemsLine);
	string lsOpened = GamerFarm.Core.SpareRun.OpenedSaid("s&box Booster Pack", ["Flying Contraption", "Flying Contraption", "Flying Contraption"], 1).ToEnglish();
	Check("short lines: an opened pack says the same card once with how many - \"opened s&box pack: 3× Flying Contraption (1 new)\"",
		lsOpened == "opened s&box pack: 3× Flying Contraption (1 new)", lsOpened);
	Check("short lines: a card's game in brackets is left off when the pack already names it; a foil keeps \"(foil)\"",
		(GamerFarm.Core.SpareRun.CardsSaid("- Arcane Raise - Booster Pack", ["Skull (Arcane Raise)", "Skull (Arcane Raise)", "Bone (foil)"]) == "2× Skull, Bone (foil)")
		&& (GamerFarm.Core.SpareRun.OpenedSaid("x Booster Pack", ["A"], 0).ToEnglish() == "opened x pack: A (none new)"));
	Check("short lines: a pack made is the game and the gems left - \"made s&box pack · 671 gems left\"",
		GamerFarm.Modules.Boosters.MadeSaid("s&box", 671).ToEnglish() == "made s&box pack · 671 gems left"
		&& (GamerFarm.Modules.Boosters.MadeSaid("s&box", 12345).ToEnglish() == "made s&box pack · 12,345 gems left"));
	Check("short lines: an achievement is the trophy, its name, the game and the count - how rare is a DEBUG line",
		GamerFarm.Modules.AchievementPacer.UnlockedSaid("Slice & Dice", 999982, 40, 49).ToEnglish() is { } lsAch
		&& lsAch.StartsWith("🏆 Slice & Dice · ", StringComparison.Ordinal) && lsAch.EndsWith(" · 40/49", StringComparison.Ordinal));
	Check("short lines: \"14,220h banked\" past 100 hours, \"2h10m\" under",
		(GamerFarm.Modules.CardFarmer.Hours(14220 * 60 + 3) == "14,220h") && (GamerFarm.Modules.CardFarmer.Hours(130) == "2h10m"));
	string lsKept = GamerFarm.Core.Seller.KeptSaid(new GamerFarm.Core.Seller.Offer(1, "Waveform", "Starry Background 1", 0, 0, 0, "1-x"),
		new GamerFarm.Core.Said("no price yet, tries later")).ToEnglish();
	Check("short lines: an item kept back from listing says so once - \"Starry Background 1 (Waveform): no price yet, tries later\"",
		lsKept == "Starry Background 1 (Waveform): no price yet, tries later", lsKept);

	// The spare look's answer, when it comes after the command line was answered: one line, not 25.
	var lsPlan = new GamerFarm.Core.SparePlan([
		new(lsMetro, GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("g"), 8, 80),
		new(lsMetro with { AssetId = 2 }, GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("g"), 6, 60),
		new(lsMetro with { AssetId = 3 }, GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("s"), 15, 0, 15, 13)]);
	var lsLook = new GamerFarm.Core.SpareRun.Look(lsPlan, 20, [], new HashSet<ulong>(), GamerFarm.Core.SpareLedger.Load("ls-brief"),
		new GamerFarm.Core.SpareRules { On = true, DailyItems = 50 }, StillPricing: 351);
	string lsBrief = GamerFarm.Core.SpareRun.Brief(lsLook, null);
	string lsDid = GamerFarm.Core.SpareRun.Brief(lsLook, new GamerFarm.Core.SpareRun.Done(18, 510, 0, null, null));
	Check("short lines: a spare look in one line - \"spare: 2 → gems, 1 to sell · today 0/50\"",
		lsBrief == "spare: 2 → gems, 1 to sell · today 0/50", lsBrief);
	Check("short lines: what a look did in one line - \"spare: 18 → 510 gems, 0 listed\"", lsDid.StartsWith("spare: 18 → 510 gems, 0 listed", StringComparison.Ordinal), lsDid);
	Check("short lines: nothing to do says why - still pricing",
		GamerFarm.Core.SpareRun.Brief(lsLook with { Plan = new GamerFarm.Core.SparePlan([]) }, null) == "spare: nothing to do · still pricing 351");
	Check("short lines: a 'spare preview' or 'spare do' answering late logs that one line, the whole answer only in the debug log",
		LsSrc("Commands.Spare.cs").Contains("Key: \"spare preview\", Brief: SpareBrief", StringComparison.Ordinal)
		&& LsSrc("Commands.Spare.cs").Contains("Key: \"spare do\", Brief: SpareBrief", StringComparison.Ordinal)
		&& LsSrc("Commands.cs").Contains("if (job.Brief?.Invoke(name) is { Length: > 0 } brief) {", StringComparison.Ordinal));
	Check("short lines: the \"spare items left alone\" debug line is cut at 300 characters",
		(GamerFarm.Core.SpareRun.LeftAloneMax == 300) && LsSrc("Core/SpareRun.cs").Contains("Columns.ClipChars(left, LeftAloneMax, \"...\")", StringComparison.Ordinal));

	// The heartbeat's own words: what's left of the sitting, today's played time, no "invisible" or day count asleep.
	object LsStatus(string doing, string persona, string sitting, string today, bool quiet, string logDoing = "", string logSitting = "", string logToday = "") {
		object s = new GamerFarm.Core.BotStatus(new GamerFarm.Core.Said(doing), new GamerFarm.Core.Said(persona), new GamerFarm.Core.Said(sitting),
			new GamerFarm.Core.Said(today), "", default, 0, 0, 0, 0);
		foreach ((string name, object value) in new (string, object)[] { ("QuietToday", quiet), ("LogDoing", new GamerFarm.Core.Said(logDoing)),
			("LogSitting", new GamerFarm.Core.Said(logSitting)), ("LogToday", new GamerFarm.Core.Said(logToday)) }) {
			typeof(GamerFarm.Core.BotStatus).GetProperty(name)!.SetValue(s, value);
		}

		return s;
	}

	string LsSays(object s) => ((GamerFarm.Core.BotStatus) s).Line().ToEnglish();
	Check("status line: playing says what's left of the sitting and today's time",
		LsSays(LsStatus("playing Counter-Strike 2", "", "1h41m/1h49m", "2h10m/5h32m today", false, logSitting: "8m left", logToday: "2h10m today"))
		== "playing Counter-Strike 2 · 8m left · 2h10m today");
	Check("status line: asleep says the games and when it's up - not \"invisible\" or the day's count every half hour",
		LsSays(LsStatus("asleep, idling 8 game(s)", "invisible", "2h10m to go", "1h05m/5h32m today", true, "asleep · 8 games", "up in 2h10m", "1h05m today"))
		== "asleep · 8 games · up in 2h10m");
	Check("status line: idling with nothing to farm is the name and how many more games",
		LsSays(LsStatus("idling 💀nocat.lol/gamerfarm💀 +8", "", "", "nothing to farm", true)) == "idling 💀nocat.lol/gamerfarm💀 +8");

	// Every line someone sees all day, at its longest real values: about 60 characters at most (the window's width).
	string[] lsCommon = [
		new GamerFarm.Core.Said("signed in").ToEnglish(),
		new GamerFarm.Core.Said("starting · signs in in {0}s", 33).ToEnglish(),
		new GamerFarm.Core.Said("signing out in {0}s", 20).ToEnglish(),
		new GamerFarm.Core.Said("warming up · {0}", "19m").ToEnglish(),
		new GamerFarm.Core.Said("plan restored · {0}/{1} · bed {2}", "54m", "5h32m", "02:00").ToEnglish(),
		new GamerFarm.Core.Said("rep4rep {0}/{0} · next ~{1}", 10, "21:40").ToEnglish(),
		new GamerFarm.Core.Said("achievements: {0} games to hunt", 714).ToEnglish(),
		new GamerFarm.Core.Said("Steam maintenance · back in ~{0}m", 4).ToEnglish(),
		new GamerFarm.Core.Said("update · signing out {0} {1}/{2}", "kylro", 1, 3).ToEnglish(),
		new GamerFarm.Core.Said("in the tray · right-click for menu").ToEnglish(),
		new GamerFarm.Core.Said("no cards left · idling {0}{1}", new GamerFarm.Core.Said("{0} game(s)", 8), new GamerFarm.Core.Said(" · {0} banked", "14,220h")).ToEnglish(),
		new GamerFarm.Core.Said("asleep · {0} games · up {1}", 8, "14:46").ToEnglish(),
		lsGemsLine, lsOpened, GamerFarm.Modules.Boosters.MadeSaid("s&box", 671).ToEnglish(), lsBrief];
	Check("short lines: the common lines fit the small window - 64 columns at most",
		lsCommon.All(static l => GamerFarm.Columns.Width(l) <= 64), string.Join(" | ", lsCommon.Where(static l => GamerFarm.Columns.Width(l) > 64)));
	Check("short lines: none of the old long wordings is left in what's logged",
		new[] { ("Core/SpareRun.cs", "beats selling\", "), ("Core/Seller.cs", "instead of listing it"), ("Modules/CardFarmer.cs", "new Said(\" · {0} by gamer.farm\""),
			("Core/Bot.cs", "(Gap between logins)"), ("Modules/Boosters.Auto.cs", "made a {0} booster ({1} gems") }
			.All(p => !LsSrc(p.Item1).Contains(p.Item2, StringComparison.Ordinal)));
}

// ── 1.8.1: selling - a price that went up is listed, held items free their slot ──
internal static async Task Block259Async() {
	string slRoot = Path.Combine(Path.GetTempPath(), "nf-sellfree-" + Guid.NewGuid().ToString("N"));
	string slRealRoot = GamerFarm.Config.ConfigStore.Root;
	Directory.CreateDirectory(Path.Combine(slRoot, "config"));

	try {
		GamerFarm.Config.ConfigStore.UseRoot(slRoot);
		string slToday = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
		var slRules = new GamerFarm.Core.SpareRules { On = true, PerRun = 10, DailyItems = 50, DailyValueCents = 1000, MaxPriceCents = 50 };

		// A price that went up since it was counted: listed at the real price while it fits today's value limit.
		var slUp = GamerFarm.Core.SpareLedger.Load("sl-up");
		slUp.Day = slToday;
		slUp.DoneItems = 10;
		slUp.DoneCents = 900;
		Check("selling: a price that went up since it was counted still lists, and today's value counts the new price",
			GamerFarm.Core.SpareRun.Fits(slUp, slRules, 16, 23, DateTime.Now) && (slUp.DoneCents == 907) && (slUp.DoneItems == 10), $"{slUp.DoneCents}");
		Check("selling: a price that didn't go up lists as counted, nothing added",
			GamerFarm.Core.SpareRun.Fits(slUp, slRules, 16, 12, DateTime.Now) && (slUp.DoneCents == 907));
		slUp.DoneCents = 995;
		Check("selling: a price that went up past today's value limit is kept, and nothing is added",
			!GamerFarm.Core.SpareRun.Fits(slUp, slRules, 16, 23, DateTime.Now) && (slUp.DoneCents == 995));
		Check("selling: kept for the day's value says so in short words",
			new GamerFarm.Core.Said(GamerFarm.Core.Seller.WentUpWhy, "0.23 CAD").ToEnglish() == "price went up to 0.23 CAD · over today's value limit, not listed");

		// Two sales held back at the market: their two slots of today's 50 are free again in the same look, for the gems.
		var slLedger = GamerFarm.Core.SpareLedger.Load("sl-free");
		slLedger.Approved = true;
		slLedger.Day = slToday;
		slLedger.DoneItems = 48;
		GamerFarm.Core.SpareItem SlCard(ulong id) => new(id, 999983, GamerFarm.Core.SpareKind.Card, $"999983-C{id}", $"C{id}", true, true);
		var slPlan = new GamerFarm.Core.SparePlan([
			new(SlCard(1), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("s"), 30, 0, 30, 26),
			new(SlCard(2), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("s"), 29, 0, 29, 25),
			new(SlCard(3), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("g"), 5, 40),
			new(SlCard(4), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("g"), 4, 40)]);
		var slSteam = new KeepsSalesSteam();
		var slDone = await GamerFarm.Core.SpareRun.ActAsync(slPlan, slRules, slLedger, slSteam, "sl-free", static () => DateTime.Now, CancellationToken.None);
		Check("selling: two sales held back free their two slots in the same look - the gems after them are done",
			(slDone.GemItems == 2) && (slDone.Sold == 0) && slSteam.Ground.SequenceEqual([3UL, 4UL]) && (slLedger.DoneItems == 50) && (slDone.Stopped == null),
			$"gems {slDone.GemItems}, ground [{string.Join(",", slSteam.Ground)}], today {slLedger.DoneItems}, stopped {slDone.Stopped?.ToEnglish()}");
		Check("selling: a sale held back is tried once a look, not again in the same look", slSteam.Offered.SequenceEqual([1UL, 2UL]), string.Join(",", slSteam.Offered));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(slRealRoot);
		try { Directory.Delete(slRoot, true); } catch (IOException) { }
	}
}

// ── 1.8.1: a listing said when it's on the market ──
internal static void Block260() {
	string LvSrc(string rel) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
	DateTime lvNow = DateTime.UtcNow;
	var lvWaiting = new GamerFarm.Core.OurListings.Entry(70, "204180-Starry Background 1", 19, lvNow.AddMinutes(-3), Tracked: true, BuyerCents: 22);
	var lvOther = new GamerFarm.Core.OurListings.Entry(71, "204180-Other", 10, lvNow.AddMinutes(-3), Tracked: true, BuyerCents: 12);
	List<GamerFarm.Core.OurListings.Entry> lvBefore = [lvWaiting, lvOther];
	var lvUp = new GamerFarm.Core.Seller.Listing(7001, 70, "204180-Starry Background 1", 19, lvNow.AddMinutes(-3), false);
	var lvPending = new GamerFarm.Core.Seller.Listing(7002, 71, "204180-Other", 10, lvNow.AddMinutes(-3), true);
	var (lvAfter, lvDeclined, lvSold) = GamerFarm.Core.OurListings.JudgeAll(lvBefore, [lvUp, lvPending], true, null, lvNow);
	List<GamerFarm.Core.OurListings.Entry> lvLive = GamerFarm.Core.OurListings.WentLive(lvBefore, lvAfter);
	Check("listing live: one confirmed in the Steam app since the last look is found as it goes up - one still waiting isn't",
		(lvLive.Count == 1) && (lvLive[0].AssetId == 70) && (lvDeclined.Count == 0) && (lvSold.Count == 0));
	Check("listing live: already up before isn't said again",
		GamerFarm.Core.OurListings.WentLive(lvAfter, GamerFarm.Core.OurListings.JudgeAll(lvAfter, [lvUp, lvPending], true, null, lvNow).Entries).Count == 0);
	string lvLine = GamerFarm.Core.SpareRun.LiveSaid(lvWaiting.Hash, lvWaiting.BuyerCents, 20).ToEnglish();
	Check("listing live: the line is short - \"Starry Background 1 is on the market · 0.22 CAD\"",
		lvLine == "Starry Background 1 is on the market · 0.22 CAD", lvLine);
	var lvMany = Enumerable.Range(0, 29).Select(i => new GamerFarm.Core.OurListings.Entry((ulong) (100 + i), $"1-Thing {i}", 2, lvNow, Tracked: true, Active: true, BuyerCents: i == 0 ? 16 : 3)).ToList();
	string lvAll = GamerFarm.Core.SpareRun.LiveAllSaid(lvMany, 20).ToEnglish();
	string soldAll = GamerFarm.Core.SpareRun.SoldAllSaid(lvMany.Take(5).ToList(), 20).ToEnglish();
	Check("listing live: a batch confirmed at once is one line in the window - \"29 listings on the market · 1.00 CAD\", \"sold 5 items · you got 0.10 CAD\" - each still in the log file",
		(lvAll == "29 listings on the market · 1.00 CAD") && (soldAll == "sold 5 items · you got 0.10 CAD") && (GamerFarm.Core.SpareRun.EachOwnLine == 3)
		&& LvSrc("Core/SpareRun.cs").Contains("if (live.Count > EachOwnLine) {", StringComparison.Ordinal) && LvSrc("Core/SpareRun.cs").Contains("Log.Debug(said, account);", StringComparison.Ordinal),
		lvAll + " / " + soldAll);
	Check("listing live: with no price known it's just the name",
		GamerFarm.Core.SpareRun.LiveSaid("1-Thing", 0, 20).ToEnglish() == "Thing is on the market");
	Check("listing live: while a listing waits on its confirmation, a light look at the market every 5 to 10 minutes - only then",
		LvSrc("Modules/SpareItems.cs").Contains("OurListings.Undecided(Bot.Name)", StringComparison.Ordinal)
		&& LvSrc("Modules/SpareItems.cs").Contains("await SpareRun.CheckPendingAsync(Bot, ct)", StringComparison.Ordinal)
		&& LvSrc("Modules/SpareItems.cs").Contains("_pendingAt = DateTime.UtcNow + Rng.Minutes(5, 10);", StringComparison.Ordinal));
	Check("listing live: the look and the light check say the same lines - on the market, sold, declined",
		LvSrc("Core/SpareRun.cs").Contains("Say(live.Count > EachOwnLine, LiveSaid(e.Hash, e.BuyerCents, currency), bot.Name);", StringComparison.Ordinal)
		&& LvSrc("Core/SpareRun.cs").Contains("await JudgeListingsAsync(bot, listings, currency, rules, memory, now, ct).ConfigureAwait(false);", StringComparison.Ordinal));
}

// ── 1.8.1: live stats - gems, badges, packs and items sold in the totals ──
internal static void Block261() {
	string lxRealRoot = GamerFarm.Config.ConfigStore.Root;
	string lxRoot = Path.Combine(Path.GetTempPath(), "nf-livextra-" + Guid.NewGuid().ToString("N"));
	bool lxWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	GamerFarm.Config.GlobalConfig lxLiveWas = GamerFarm.Config.Live.Global;
	MethodInfo lxReset = typeof(GamerFarm.Core.FarmTotals).GetMethod("Reset", BindingFlags.Static | BindingFlags.NonPublic)!;
	MethodInfo lxHistReload = typeof(GamerFarm.Core.History).GetMethod("Reload", BindingFlags.Static | BindingFlags.NonPublic)!;
	FieldInfo lxGap = typeof(GamerFarm.Core.FarmTotals).GetField("_batchGap", BindingFlags.Static | BindingFlags.NonPublic)!;
	object? lxGapWas = lxGap.GetValue(null);
	FieldInfo lxPast = typeof(GamerFarm.Core.FarmTotals).GetField("PastTotals", BindingFlags.Static | BindingFlags.NonPublic)!;
	object? lxPastWas = lxPast.GetValue(null);
	lxGap.SetValue(null, TimeSpan.Zero);
	lxPast.SetValue(null, new Func<(double, int, int, int)>(static () => (0, 0, 0, 0)));

	try {
		GamerFarm.Config.ConfigStore.UseRoot(lxRoot);
		lxReset.Invoke(null, null);
		lxHistReload.Invoke(null, null);
		DateTime lx0 = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
		GamerFarm.Config.GlobalConfig lxShare = new(), lxShareOff = new() { ShareFarmTotals = false }, lxCountOff = new() { CountMeAsUser = false };

		// Off: nothing counted.
		GamerFarm.Core.FarmTotals.Note(lxShareOff, GamerFarm.Core.FarmTotals.Extra.Gems, lx0);
		GamerFarm.Core.FarmTotals.Note(lxCountOff, GamerFarm.Core.FarmTotals.Extra.Badge, lx0);
		Check("live extras: with sharing off, no item into gems, badge, pack or sale is counted", GamerFarm.Core.FarmTotals.UnsentExtras() == (0, 0, 0, 0));

		// The very first thing counted starts counting - and is in the counter: no catch-up has these.
		GamerFarm.Core.FarmTotals.Note(lxShare, GamerFarm.Core.FarmTotals.Extra.Pack, lx0);
		Check("live extras: the one that starts counting is counted, not lost to a catch-up (the history never had these)",
			GamerFarm.Core.FarmTotals.UnsentExtras() == (0, 0, 1, 0) && (GamerFarm.Core.FarmTotals.UnsentOld().LiveSince == lx0));

		for (int i = 0; i < 3; i++) GamerFarm.Core.FarmTotals.Note(lxShare, GamerFarm.Core.FarmTotals.Extra.Gems, lx0.AddMinutes(10));
		GamerFarm.Core.FarmTotals.Note(lxShare, GamerFarm.Core.FarmTotals.Extra.Badge, lx0.AddMinutes(20));
		GamerFarm.Core.FarmTotals.Note(lxShare, GamerFarm.Core.FarmTotals.Extra.Badge, lx0.AddMinutes(20));
		GamerFarm.Core.FarmTotals.Note(lxShare, GamerFarm.Core.FarmTotals.Extra.Sold, lx0.AddMinutes(30));
		Check("live extras: each kind is counted on its own", GamerFarm.Core.FarmTotals.UnsentExtras() == (3, 2, 1, 1), $"{GamerFarm.Core.FarmTotals.UnsentExtras()}");
		GamerFarm.Core.FarmTotals.Batch? lxB = GamerFarm.Core.FarmTotals.ForPing(lxShare, 1, lx0.AddHours(1));
		Check("live extras: with no hours or cards, a batch is still made for them", lxB is { Hours: 0, Cards: 0, Gems: 3, Badges: 2, Packs: 1, Sold: 1 }, $"{lxB}");
		Check("live extras: ...and the counters start again from 0", GamerFarm.Core.FarmTotals.UnsentExtras() == (0, 0, 0, 0));
		lxReset.Invoke(null, null);
		Check("live extras: the batch waiting is the same one after a restart, extras and all", GamerFarm.Core.FarmTotals.ForPing(lxShare, 1, lx0.AddHours(1).AddMinutes(1)) == lxB);
		GamerFarm.Core.FarmTotals.Acknowledged(lxB!.B, lx0.AddHours(1).AddMinutes(1));

		// The caps: 2 accounts over the 10 minutes since that batch - 60 items into gems, 10 badges, 30 packs and 60 sales an account an hour.
		foreach (GamerFarm.Core.FarmTotals.Extra kind in Enum.GetValues<GamerFarm.Core.FarmTotals.Extra>()) {
			for (int i = 0; i < 500; i++) GamerFarm.Core.FarmTotals.Note(lxShare, kind, lx0.AddHours(1).AddMinutes(5));
		}
		GamerFarm.Core.FarmTotals.Batch? lxCap = GamerFarm.Core.FarmTotals.ForPing(lxShare, 2, lx0.AddHours(1).AddMinutes(10));
		Check("live extras: capped per account per hour (2 accounts × 10 min: 20 into gems, 3 badges, 10 packs, 20 sold)",
			lxCap is { Gems: 20, Badges: 3, Packs: 10, Sold: 20 }, $"{lxCap}");
		Check("live extras: what's over the cap is dropped, not carried over", GamerFarm.Core.FarmTotals.UnsentExtras() == (0, 0, 0, 0));
		GamerFarm.Core.FarmTotals.Acknowledged(lxCap!.B, lx0.AddHours(1).AddMinutes(10));

		// Sharing switched off drops the fresh extras too.
		GamerFarm.Core.FarmTotals.Note(lxShare, GamerFarm.Core.FarmTotals.Extra.Sold, lx0.AddHours(4));
		GamerFarm.Core.FarmTotals.ForPing(lxShareOff, 2, lx0.AddHours(5));
		Check("live extras: switching sharing off drops what's fresh of them too", GamerFarm.Core.FarmTotals.UnsentExtras() == (0, 0, 0, 0));

		// A batch saved by 1.8.0 (no extras in it) still loads and goes as it was.
		string lxPath = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "farm-totals.json");
		File.WriteAllText(lxPath, """{"FreshMinutes":0,"FreshCards":0,"FreshSince":"2026-10-13T12:00:00Z","Pending":{"B":"0123456789abcdef","Hours":2.5,"Cards":3,"Made":"2026-10-13T12:00:00Z","Start":"2026-10-13T06:00:00Z","Accounts":1},"LiveSince":"2026-10-01T00:00:00Z","Old":null}""");
		lxReset.Invoke(null, null);
		GamerFarm.Core.FarmTotals.Batch? lxOld = GamerFarm.Core.FarmTotals.ForPing(lxShare, 1, lx0.AddHours(6));
		Check("live extras: a batch saved before 1.8.1 loads with none of them and goes unchanged", lxOld is { B: "0123456789abcdef", Hours: 2.5, Cards: 3, Gems: 0, Badges: 0, Packs: 0, Sold: 0 }, $"{lxOld}");
		using (System.Text.Json.JsonDocument oldBody = System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(1, lxOld, null, lx0.AddHours(6)))) {
			Check("live extras: ...and its ping is the body it always was (no g/bd/p/sd)",
				oldBody.RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(["id", "v", "os", "a", "h", "c", "b", "s", "e", "n"]));
		}

		// The body: each only when there's one, after the fields an older gamer.mom knows; well under 512 bytes.
		GamerFarm.Core.FarmTotals.Batch lxSome = new("0123456789abcdef", 1.5, 2, lx0, lx0.AddHours(-6), 2, Gems: 30, Badges: 0, Packs: 4, Sold: 9);
		using (System.Text.Json.JsonDocument someBody = System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(2, lxSome, null, lx0))) {
			Check("live extras: the ping carries g (into gems), p (packs) and sd (sold) - bd left out at 0",
				someBody.RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(["id", "v", "os", "a", "h", "c", "b", "s", "e", "n", "g", "p", "sd"])
				&& (someBody.RootElement.GetProperty("g").GetInt32() == 30) && (someBody.RootElement.GetProperty("p").GetInt32() == 4)
				&& (someBody.RootElement.GetProperty("sd").GetInt32() == 9));
		}
		GamerFarm.Core.FarmTotals.Batch lxHuge = new("0123456789abcdef", 32000.5, int.MaxValue, lx0, lx0.AddDays(-7), 1000, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
		GamerFarm.Core.FarmTotals.CatchUp lxHugeOld = new("fedcba9876543210", 1000.0 * 401 * 32 * 24, int.MaxValue, 1000, 401, lx0);
		Check("live extras: the biggest ping there can be is still well under gamer.mom's 512 bytes",
			System.Text.Encoding.UTF8.GetByteCount(GamerFarm.Core.UserCount.Body(1000, lxHuge, lxHugeOld, lx0)) < 400,
			GamerFarm.Core.UserCount.Body(1000, lxHuge, lxHugeOld, lx0));

		// Fed by the history, which keeps them per account and day too.
		lxReset.Invoke(null, null);
		if (File.Exists(lxPath)) File.Delete(lxPath);
		GamerFarm.Config.Live.Global = lxShare;
		GamerFarm.Core.FarmTotals.ForPing(lxShare, 1, DateTime.UtcNow);
		GamerFarm.Core.History.Record(GamerFarm.Stats.KindBadge, "lx-acct", DateTime.UtcNow);
		GamerFarm.Core.History.Note(GamerFarm.Core.FarmTotals.Extra.Gems, "lx-acct", DateTime.UtcNow);
		GamerFarm.Core.History.Note(GamerFarm.Core.FarmTotals.Extra.Pack, "lx-acct", DateTime.UtcNow);
		GamerFarm.Core.History.Note(GamerFarm.Core.FarmTotals.Extra.Sold, "lx-acct", DateTime.UtcNow);
		Check("live extras: a badge crafted (Stats' badge), an item into gems, a pack and a sale from the history all reach the totals",
			GamerFarm.Core.FarmTotals.UnsentExtras() == (1, 1, 1, 1), $"{GamerFarm.Core.FarmTotals.UnsentExtras()}");
		GamerFarm.Core.History.Save();
		lxHistReload.Invoke(null, null);
		string lxMonth = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "history", DateTime.Now.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) + ".json");
		string lxMonthText = File.Exists(lxMonth) ? File.ReadAllText(lxMonth) : "";
		Check("live extras: the day's history keeps them (and reads them back)", lxMonthText.Contains("\"Gems\":1", StringComparison.Ordinal)
			&& lxMonthText.Contains("\"Badges\":1", StringComparison.Ordinal) && lxMonthText.Contains("\"Packs\":1", StringComparison.Ordinal)
			&& lxMonthText.Contains("\"Sold\":1", StringComparison.Ordinal), lxMonthText);
		GamerFarm.Core.History.Save();
		Check("live extras: ...still there after it's read back and saved again", File.ReadAllText(lxMonth).Contains("\"Packs\":1", StringComparison.Ordinal));

		// Only what Steam said was done counts.
		GamerFarm.Core.LiveSpareSteam.Counted("lx-acct", (true, 120, null));
		GamerFarm.Core.LiveSpareSteam.Counted("lx-acct", (false, 0, "expired"));
		GamerFarm.Core.LiveSpareSteam.Opened("lx-acct", (true, ["A", "B", "C"], null));
		GamerFarm.Core.LiveSpareSteam.Opened("lx-acct", (false, [], "no"));
		Check("live extras: an item into gems or a pack counts only on Steam's yes", GamerFarm.Core.FarmTotals.UnsentExtras() == (2, 1, 2, 1), $"{GamerFarm.Core.FarmTotals.UnsentExtras()}");

		// A sale counts once: when the market history first says it sold.
		DateTime lxNow = DateTime.UtcNow;
		GamerFarm.Core.OurListings.Add("lx-acct", 77, "753-Lx Card", 26, lxNow.AddDays(-1), 30);
		GamerFarm.Core.OurListings.History lxHist = new([new(77, "753-Lx Card", 26, lxNow.AddHours(-2))], DateTime.MinValue);
		var (_, lxSold, _, _) = GamerFarm.Core.OurListings.ReviewAll("lx-acct", [], lxHist, lxNow);
		var (_, lxSoldAgain, _, _) = GamerFarm.Core.OurListings.ReviewAll("lx-acct", [], lxHist, lxNow.AddHours(1));
		Check("live extras: a sale the market history confirms counts once - never again on the next look",
			(lxSold.Count == 1) && (lxSoldAgain.Count == 0) && (GamerFarm.Core.FarmTotals.UnsentExtras().Sold == 2), $"{GamerFarm.Core.FarmTotals.UnsentExtras()}");

		// The setting says what's shared.
		GamerFarm.Config.SettingDef lxDef = GamerFarm.Config.Settings.FindGlobal("ShareFarmTotals")!;
		Check("live extras: the setting is \"Share my farming totals\" and says gems, badges, packs and items sold go too",
			(lxDef.Label == "Share my farming totals") && lxDef.Tooltip.Contains("gems", StringComparison.Ordinal) && lxDef.Tooltip.Contains("badges", StringComparison.Ordinal)
			&& lxDef.Tooltip.Contains("booster packs", StringComparison.Ordinal) && lxDef.Tooltip.Contains("sold on the market", StringComparison.Ordinal));
	} finally {
		GamerFarm.Config.Live.Global = lxLiveWas;
		GamerFarm.Log.Suppressed = lxWasSuppressed;
		lxGap.SetValue(null, lxGapWas);
		lxPast.SetValue(null, lxPastWas);
		GamerFarm.Config.ConfigStore.UseRoot(lxRealRoot);
		lxReset.Invoke(null, null);

		TestTemp.Gone(lxRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.1: nobody sells it - gems instead ──
internal static void Block262() {
	string spSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Spare.cs"));
	Check("spare: an item nobody sells becomes gems when gems are allowed (it can't be sold, gems need no market)",
		spSrc.Contains("new Said(\"{0} gems - nobody sells it on the market\", goo)", StringComparison.Ordinal) && spSrc.Contains("if ((r.Action is 0 or 1) && (item.GooType > 0)) {", StringComparison.Ordinal));
}

// ── 1.8.1: when it gets on and goes to bed ──
internal static async Task Block263Async() {
	const BindingFlags GbStat = BindingFlags.NonPublic | BindingFlags.Static;
	const BindingFlags GbInst = BindingFlags.NonPublic | BindingFlags.Instance;
	Type gbT = typeof(GamerFarm.Modules.HumanMode);
	Type gbRhythmT = gbT.Assembly.GetType("GamerFarm.Modules.DayRhythm")!;
	Type gbExtrasT = gbT.Assembly.GetType("GamerFarm.Modules.DayExtras")!;
	MethodInfo gbRoll = gbT.GetMethod("RollDayWith", GbStat)!;
	string gbRepo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
	string GbSrc(string rel) => File.ReadAllText(Path.Combine(gbRepo, rel)).Replace("\r\n", "\n");
	int GbI(object d, string n) => (int) d.GetType().GetProperty(n)!.GetValue(d)!;
	bool GbB(object d, string n) => (bool) d.GetType().GetProperty(n)!.GetValue(d)!;
	// Minutes from the plan day's midnight to its bedtime - past 1440 is the next morning.
	int GbBedAt(object d) => (GbB(d, "BedIsTomorrow") ? 1440 : 0) + (GbI(d, "BedHour") * 60) + GbI(d, "BedMinute");
	// How far a time is from a clock time, either way round the clock.
	int GbApart(int a, int clock) {
		int diff = Math.Abs((((a % 1440) + 1440) % 1440) - clock);
		return Math.Min(diff, 1440 - diff);
	}
	object GbExtras(bool late, int lateMin, GamerFarm.Modules.HabitPicture? habits, double pull) =>
		Activator.CreateInstance(gbExtrasT, Activator.CreateInstance(gbRhythmT, false, 100, late, lateMin)!, habits, pull)!;
	(int Lo, int Hi) GbWindow(string m, GamerFarm.Config.BotConfig c) {
		object w = gbT.GetMethod(m, GbStat)!.Invoke(null, [c])!;
		return ((int) w.GetType().GetField("Item1")!.GetValue(w)!, (int) w.GetType().GetField("Item2")!.GetValue(w)!);
	}

	// ── the settings ──
	string[] gbNames = ["DayStartTime", "DayStartVaryMinutes", "BedTime", "BedVaryMinutes"];
	List<GamerFarm.Config.SettingDef?> gbDefs = [.. gbNames.Select(GamerFarm.Config.Settings.FindBot)];
	List<string> gbOrder = [.. GamerFarm.Config.Settings.Bot.Select(static d => d.Name)];
	Check("gets on / bed: four settings in Its day, human mode only, each 'give or take' (Show advanced) right under its time",
		gbDefs.All(static d => d is { Section: GamerFarm.Config.Settings.SecHuman, Mode: "legit", Group: "Its day" })
		&& !gbDefs[0]!.Advanced && gbDefs[1]!.Advanced && !gbDefs[2]!.Advanced && gbDefs[3]!.Advanced
		&& (gbOrder.IndexOf("DayStartVaryMinutes") == gbOrder.IndexOf("DayStartTime") + 1) && (gbOrder.IndexOf("BedVaryMinutes") == gbOrder.IndexOf("BedTime") + 1),
		string.Join(", ", gbDefs.Select(static d => $"{d?.Name}:{d?.Group}:{d?.Mode}")));
	Check("gets on / bed: 'Gets on at' and 'Goes to bed at' are times of day; each 'give or take' is minutes, 0 to 360",
		gbDefs[0] is { Kind: GamerFarm.Config.SettingKind.Time, Label: "Gets on at" } && gbDefs[2] is { Kind: GamerFarm.Config.SettingKind.Time, Label: "Goes to bed at" }
		&& gbDefs[1] is { Kind: GamerFarm.Config.SettingKind.Int, Label: "Gets on, give or take", Min: 0, Max: 360 }
		&& gbDefs[3] is { Kind: GamerFarm.Config.SettingKind.Int, Label: "Goes to bed, give or take", Min: 0, Max: 360 }
		&& (GamerFarm.Config.Settings.UnitOf(gbDefs[1]!) == "minutes") && (GamerFarm.Config.Settings.UnitOf(gbDefs[3]!) == "minutes"));
	var gbFresh = new GamerFarm.Config.BotConfig();
	Check("gets on / bed: by default on at 13:00 give or take 2 hours, bed at 02:00 give or take 1",
		(gbFresh.DayStartTime == 13 * 60) && (gbFresh.DayStartVaryMinutes == 120) && (gbFresh.BedTime == 2 * 60) && (gbFresh.BedVaryMinutes == 60));
	Check("gets on / bed: every explanation is plain, with an example, and learning says it stays inside the times",
		gbDefs.All(static d => d!.Tooltip.Contains("11:00", StringComparison.Ordinal) || d.Tooltip.Contains("02:00", StringComparison.Ordinal))
		&& GamerFarm.Config.Settings.FindBot("LearnFromOwner")!.Tooltip.Contains("never outside them", StringComparison.Ordinal));

	// ── old configs ──
	var gbOld = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"LegitMode\":true,\"DayStartHour\":11,\"BedHour\":1}")!;
	Check("gets on / bed: a config from before reads the same - DayStartHour 11 is 11:00, BedHour 1 is 01:00, varying by the defaults",
		(gbOld.DayStartTime == 11 * 60) && (gbOld.BedTime == 60) && (gbOld.DayStartVaryMinutes == 120) && (gbOld.BedVaryMinutes == 60),
		$"{gbOld.DayStartTime} {gbOld.BedTime}");
	var gbNew = new GamerFarm.Config.BotConfig { DayStartTime = 11 * 60 + 30, BedTime = 75, DayStartVaryMinutes = 30 };
	string gbJson = System.Text.Json.JsonSerializer.Serialize(gbNew);
	var gbBack = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>(gbJson)!;
	var gbSwapped = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"DayStartTime\":690,\"DayStartHour\":11,\"BedTime\":75,\"BedHour\":1}")!;
	Check("gets on / bed: saved and read back it keeps its minutes, in either order - and still writes the hour an older version reads",
		(gbBack.DayStartTime == 690) && (gbBack.BedTime == 75) && (gbBack.DayStartVaryMinutes == 30) && (gbSwapped.DayStartTime == 690) && (gbSwapped.BedTime == 75)
		&& gbJson.Contains("\"DayStartHour\":11", StringComparison.Ordinal) && gbJson.Contains("\"BedHour\":1", StringComparison.Ordinal),
		$"{gbBack.DayStartTime} {gbSwapped.DayStartTime}");

	// ── the console ──
	var gbC = new GamerFarm.Config.BotConfig();
	GamerFarm.Config.SettingDef gbOn = GamerFarm.Config.Settings.FindBot("DayStartTime")!;
	string? GbSet(string raw) => GamerFarm.Config.Settings.Apply(gbC, gbOn, raw);
	bool gbAll = (GamerFarm.Config.Settings.Apply(gbC, GamerFarm.Config.Settings.FindBot("DayStartHour")!, "13") == null) && (gbC.DayStartTime == 780)
		&& (GbSet("11:30") == null) && (gbC.DayStartTime == 690) && (GbSet("9:45pm") == null) && (gbC.DayStartTime == 21 * 60 + 45)
		&& (GbSet("12am") == null) && (gbC.DayStartTime == 0) && (GbSet("12:15 AM") == null) && (gbC.DayStartTime == 15) && (GbSet("23:59") == null) && (gbC.DayStartTime == 1439)
		&& (GbSet("7") == null) && (gbC.DayStartTime == 420) && (GamerFarm.Config.Settings.Show(gbC, gbOn) == "07:00");
	int gbKept = gbC.DayStartTime;
	bool gbRefused = new[] { "24:00", "11:60", "13pm", "soon", "-1", "", "２１:00", "1:5" }.All(r => GbSet(r) != null) && (gbC.DayStartTime == gbKept);
	Check("gets on / bed: the console takes 11:30, 9:45pm, 12:15 AM or a plain hour - and the old names DayStartHour and BedHour still reach them",
		gbAll && gbRefused && (GamerFarm.Config.Settings.FindBot("BedHour")?.Name == "BedTime"), $"{gbC.DayStartTime}");
	MethodInfo gbClamp = typeof(GamerFarm.Web.WebHost).GetMethods(GbStat).Single(static m => (m.Name == "Clamp") && (m.GetParameters().Length == 2) && (m.GetParameters()[0].ParameterType == typeof(object)));
	var gbPage = new GamerFarm.Config.BotConfig { DayStartTime = 690, BedTime = 5000, BedVaryMinutes = 400 };
	var gbAdjusted = (List<string>) gbClamp.Invoke(null, [gbPage, GamerFarm.Config.Settings.Bot])!;
	Check("gets on / bed: a dashboard save keeps 11:30 as it is, and a time that isn't one goes back to the default",
		(gbPage.DayStartTime == 690) && (gbPage.BedTime == 120) && (gbPage.BedVaryMinutes == 60) && (gbAdjusted.Count == 2), string.Join(" | ", gbAdjusted));

	// ── the window is a hard limit: a year of days, ten times, everything pulling the other way ──
	GamerFarm.Modules.HabitPicture GbHabits(int startMin, int minutes) {
		var o = new GamerFarm.Modules.OwnerHabits();
		DateTime t0 = DateTime.Now.Date;
		for (int d = 1; d <= 20; d++) {
			o.Add(new GamerFarm.Modules.OwnerHabits.Sitting { Start = t0.AddDays(-d).AddMinutes(startMin + (d % 4 * 7)), Minutes = minutes, App = 730 }, DateTime.Now);
		}
		return o.Picture(DateTime.Now, 14);
	}

	(string Name, GamerFarm.Config.BotConfig Cfg, GamerFarm.Modules.HabitPicture Habits)[] gbShapes = [
		// 11:00 give or take 30, bed 02:00 give or take 60; you play 22:15 to 03:45; nights too long to fit
		("on at 11:00 ±30, bed 02:00 ±60, you play late", new() { DayStartTime = 660, DayStartVaryMinutes = 30, BedTime = 120, BedVaryMinutes = 60, LateNightExtraHours = 6, SleepMinHours = 14, SleepMaxHours = 16 },
			GbHabits(22 * 60 + 15, 330)),
		("on at 00:30 ±60 (across midnight), bed 17:00 ±60, you play mornings", new() { DayStartTime = 30, DayStartVaryMinutes = 60, BedTime = 17 * 60, BedVaryMinutes = 60, LateNightExtraHours = 6 },
			GbHabits(7 * 60, 300)),
		("on at 23:30 ±60 (across midnight), bed 06:00 ±90, you play afternoons", new() { DayStartTime = 23 * 60 + 30, DayStartVaryMinutes = 60, BedTime = 6 * 60, BedVaryMinutes = 90, SleepMinHours = 3, SleepMaxHours = 4 },
			GbHabits(12 * 60, 200)),
		("on at 11:00 exactly, bed 23:00 exactly", new() { DayStartTime = 660, DayStartVaryMinutes = 0, BedTime = 23 * 60, BedVaryMinutes = 0, LateNightExtraHours = 6, SleepMinHours = 16, SleepMaxHours = 16 },
			GbHabits(20 * 60, 400)),
		("on at 13:00 ±360, bed 02:00 ±360", new() { DayStartTime = 780, DayStartVaryMinutes = 360, BedTime = 120, BedVaryMinutes = 360, LateNightExtraHours = 6 },
			GbHabits(5 * 60 + 30, 600)),
	];

	foreach ((string name, GamerFarm.Config.BotConfig cfg, GamerFarm.Modules.HabitPicture habits) in gbShapes) {
		int days = 0, wakeOut = 0, bedOut = 0, backwards = 0, windowOut = 0;
		string first = "";
		(int lo, int hi) = GbWindow("WakeWindow", cfg);
		(int bLo, int bHi) = GbWindow("BedWindow", cfg);

		for (int seed = 1; seed <= 10; seed++) {
			Random r = new(seed * 104729);
			DateTime lastBed = DateTime.MinValue;

			for (DateTime date = new(2026, 1, 1); date < new DateTime(2027, 2, 1); date = date.AddDays(1)) {
				bool free = date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday;
				object extras = GbExtras(free || (r.Next(5) == 0), r.Next(60, 300), habits, seed % 2 == 0 ? 1.0 : 0.7);
				object d = gbRoll.Invoke(null, [cfg, date, 70, true, lastBed, r, extras])!;
				int wake = GbI(d, "WakeMinute"), bedAt = GbBedAt(d);
				days++;
				bool wOut = (GbApart(wake, cfg.DayStartTime) > cfg.DayStartVaryMinutes) || (wake < 0) || (wake > 1439);
				bool bOut = GbApart(bedAt, cfg.BedTime) > cfg.BedVaryMinutes;
				wakeOut += wOut ? 1 : 0;
				bedOut += bOut ? 1 : 0;
				backwards += bedAt <= wake ? 1 : 0;
				windowOut += (wake < lo) || (wake > hi) || (bedAt < bLo) || (bedAt > bHi) ? 1 : 0;
				if ((first.Length == 0) && (wOut || bOut)) {
					first = $"{date:ddd yyyy-MM-dd}: up {wake / 60:00}:{wake % 60:00}, bed {bedAt / 60 % 24:00}:{bedAt % 60:00}";
				}
				lastBed = date.AddMinutes(bedAt);
			}
		}

		Check($"gets on / bed, {name}: gets on inside its window every single day", wakeOut == 0, $"{wakeOut} of {days}; first {first}");
		Check($"gets on / bed, {name}: goes to bed inside its window every single day", bedOut == 0, $"{bedOut} of {days}; first {first}");
		Check($"gets on / bed, {name}: bed after getting up, and both inside the windows the day works from", (backwards == 0) && (windowOut == 0), $"{backwards} backwards, {windowOut} out");
	}

	// The windows themselves: across midnight, getting on keeps to the plan's own day; bed past midnight is the next morning.
	Check("gets on / bed: 00:30 ±60 gets on 00:00-01:30, 23:30 ±60 gets on 22:30-23:59, 11:00 ±0 at 11:00 sharp",
		(GbWindow("WakeWindow", gbShapes[1].Cfg) == (0, 90)) && (GbWindow("WakeWindow", gbShapes[2].Cfg) == (22 * 60 + 30, 1439)) && (GbWindow("WakeWindow", gbShapes[3].Cfg) == (660, 660)));
	Check("gets on / bed: bed 02:00 ±60 is the next morning, 01:00-03:00; bed 17:00 after getting on at 00:30 is that same day",
		(GbWindow("BedWindow", gbShapes[0].Cfg) == (1440 + 60, 1440 + 180)) && (GbWindow("BedWindow", gbShapes[1].Cfg) == (16 * 60, 18 * 60)));

	// Varying by 0 is that minute every day.
	{
		Random r = new(5);
		DateTime lastBed = DateTime.MinValue;
		bool exact = true;
		for (DateTime date = new(2026, 1, 1); date < new DateTime(2026, 7, 1); date = date.AddDays(1)) {
			object d = gbRoll.Invoke(null, [gbShapes[3].Cfg, date, 70, true, lastBed, r, GbExtras(true, 240, gbShapes[3].Habits, 1.0)])!;
			exact &= (GbI(d, "WakeMinute") == 660) && (GbBedAt(d) == 23 * 60);
			lastBed = date.AddMinutes(GbBedAt(d));
		}
		Check("gets on / bed: varying by 0 is that minute every day, whatever pulls on it", exact);
	}

	// ── inside the window it still looks like a person ──
	(double WeekdayWake, double WeekendWake, double Near, int Same, double FreeBed, double SchoolBed, double LastHalf) GbYear(GamerFarm.Config.BotConfig c, GamerFarm.Modules.HabitPicture? h, double pull, bool chain) {
		Random r = new(17);
		DateTime lastBed = DateTime.MinValue;
		double wd = 0, we = 0, fb = 0, sb = 0;
		int wdN = 0, weN = 0, near = 0, same = 0, lastWake = -1, n = 0, fbN = 0, sbN = 0, lastHalf = 0;
		(int lo, int hi) = GbWindow("WakeWindow", c);

		for (DateTime date = new(2026, 1, 1); date < new DateTime(2028, 1, 1); date = date.AddDays(1)) {
			object? extras = h == null ? null : GbExtras(false, 0, h, pull);
			object d = gbRoll.Invoke(null, [c, date, 70, true, chain ? lastBed : DateTime.MinValue, r, extras])!;
			int wake = GbI(d, "WakeMinute"), bedAt = GbBedAt(d);
			n++;
			if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) { we += wake; weN++; } else { wd += wake; wdN++; }
			if (date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday) { fb += bedAt; fbN++; } else { sb += bedAt; sbN++; }
			near += Math.Abs(wake - c.DayStartTime) <= c.DayStartVaryMinutes / 2 ? 1 : 0;
			same += wake == lastWake ? 1 : 0;
			lastHalf += (lastBed == DateTime.MinValue) || !chain || (wake >= lo + ((hi - lo) / 2)) ? 1 : 0;
			lastWake = wake;
			lastBed = date.AddMinutes(bedAt);
		}

		return (wd / wdN, we / weN, (double) near / n, same, fb / fbN, sb / sbN, (double) lastHalf / n);
	}

	var gbPlain = new GamerFarm.Config.BotConfig { DayStartTime = 660, DayStartVaryMinutes = 120, BedTime = 60, BedVaryMinutes = 60, SleepMinHours = 3, SleepMaxHours = 3 };
	var gbY = GbYear(gbPlain, null, 0, false);
	Check("gets on / bed: most days near the set time (within half the window), never one minute day after day",
		(gbY.Near > 0.6) && (gbY.Same < 730 / 50), $"{gbY.Near:P0} near, {gbY.Same} repeats");
	Check("gets on / bed: weekends get on earlier - still inside the window - and Friday and Saturday nights go later",
		(gbY.WeekendWake < gbY.WeekdayWake - 15) && (gbY.FreeBed > gbY.SchoolBed + 10),
		$"weekend {gbY.WeekendWake / 60:0.00}h vs {gbY.WeekdayWake / 60:0.00}h, bed {gbY.FreeBed / 60:0.00}h vs {gbY.SchoolBed / 60:0.00}h");
	var gbReap = new GamerFarm.Config.BotConfig { DayStartTime = 660, DayStartVaryMinutes = 30, BedTime = 120, BedVaryMinutes = 60, SleepMinHours = 3, SleepMaxHours = 3 };
	var gbAlone = GbYear(gbReap, null, 0, false);
	var gbLeant = GbYear(gbReap, gbShapes[0].Habits, 0.7, false);
	Check("gets on / bed: learning leans toward you only inside the window - you start at 22:15, it gets on later in 10:30-11:30, never past it",
		(gbLeant.WeekdayWake > gbAlone.WeekdayWake + 10) && (gbLeant.WeekdayWake <= 690) && (gbLeant.Same < 730 / 20),
		$"{gbLeant.WeekdayWake / 60:0.00}h vs {gbAlone.WeekdayWake / 60:0.00}h, {gbLeant.Same} repeats");
	var gbShort = GbYear(new GamerFarm.Config.BotConfig { DayStartTime = 660, DayStartVaryMinutes = 30, BedTime = 120, BedVaryMinutes = 60, SleepMinHours = 14, SleepMaxHours = 16 }, null, 0, true);
	Check("gets on / bed: a night too long for the window is cut short - it gets on in the later half of the window, not past it",
		gbShort.LastHalf > 0.999, $"{gbShort.LastHalf:P1}");

	// ── what it says: human <account> and the dashboard ──
	string gbAcct = "harness-geton-" + Guid.NewGuid().ToString("N")[..6];
	var gbBot = new GamerFarm.Core.Bot(gbAcct, new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730", DayStartTime = 660, DayStartVaryMinutes = 30, BedTime = 120, BedVaryMinutes = 60 });
	var gbMode = new GamerFarm.Modules.HumanMode(gbBot);
	gbBot.AddModule(gbMode);
	FieldInfo GbF(string f) => gbT.GetField(f, GbInst)!;
	string gbBefore = gbMode.DayLine().ToEnglish();
	GbF("_dayStamp").SetValue(gbMode, DateTime.Now.DayOfYear);
	GbF("_wakeMinuteOfDay").SetValue(gbMode, 10 * 60 + 47);
	GbF("_bedHour").SetValue(gbMode, 1);
	GbF("_bedMinute").SetValue(gbMode, 12);
	GbF("_bedIsTomorrow").SetValue(gbMode, true);
	string gbLine = gbMode.DayLine().ToEnglish();
	Check("gets on / bed: human <account> says today's times and the windows - up 10:47, bed 01:12, gets on 10:30-11:30, goes to bed 01:00-03:00",
		(gbLine == "up 10:47 · bed 01:12 · gets on 10:30-11:30 · goes to bed 01:00-03:00") && (gbBefore == "gets on 10:30-11:30 · goes to bed 01:00-03:00"),
		$"{gbLine} / {gbBefore}");
	gbBot.Cfg.DayStartVaryMinutes = 0;
	Check("gets on / bed: varying by 0 reads as one time", gbMode.DayLine().ToEnglish().Contains("gets on 11:00 ·", StringComparison.Ordinal), gbMode.DayLine().ToEnglish());
	var gbToday = gbMode.TodayTimes;
	Check("gets on / bed: the dashboard gets today's planned times as minutes of the day", gbToday is { Up: 647, Bed: 72 }, $"{gbToday}");
	await gbBot.DisposeAsync();
	string gbApp = GbSrc("src/GamerFarm/wwwroot/app.js");
	Check("gets on / bed: human <account> prints the line, the dashboard card carries today's times and the Human mode panel shows both",
		GbSrc("src/GamerFarm/Commands.cs").Contains("human.DayLine().ToEnglish()", StringComparison.Ordinal)
		&& GbSrc("src/GamerFarm/Web/WebHost.cs").Contains("Day = BotManager.ModuleOf<HumanMode>(b)?.TodayTimes", StringComparison.Ordinal)
		&& gbApp.Contains("case 'Time': {", StringComparison.Ordinal) && gbApp.Contains("card.Day", StringComparison.Ordinal)
		&& gbApp.Contains("'Today: up {0}, bed {1}.'", StringComparison.Ordinal)
		&& GbSrc("tests/e2e/dashboard.mjs").Contains("} else if (kind === 'Time') {", StringComparison.Ordinal)
		&& GbSrc("src/GamerFarm/Modules/HumanMode.cs").Contains("WakeWindow(Bot.Cfg).Lo", StringComparison.Ordinal));
	Check("gets on / bed: the docs show the new settings",
		GbSrc("docs/human-mode.md").Contains("set myaccount DayStartTime 11:00", StringComparison.Ordinal)
		&& GbSrc("docs/human-mode.md").Contains("set myaccount DayStartVaryMinutes 30", StringComparison.Ordinal)
		&& GbSrc("docs/settings.md").Contains("*Gets on at*", StringComparison.Ordinal));
}

// ── 1.8.1: human mode on or off never touches Steam Points or Spare items ──
internal static async Task Block264Async() {
	string hpRealRoot = GamerFarm.Config.ConfigStore.Root;
	string hpRoot = Path.Combine(Path.GetTempPath(), "nf-humanpoints-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(hpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(hpRoot);
	bool hpWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	GamerFarm.Config.GlobalConfig hpLiveWas = GamerFarm.Config.Live.Global;
	var hpBot = new GamerFarm.Core.Bot("hp-acct", new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730" });

	try {
		var hpMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var hpBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(hpMgr)!;
		hpBots[hpBot.Name] = hpBot;
		GamerFarm.Config.ConfigStore.SaveBot(hpBot.Name, hpBot.Cfg);
		var hpWeb = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
		MethodInfo hpSave = typeof(GamerFarm.Web.WebHost).GetMethod("SaveBotFromPage", BindingFlags.NonPublic | BindingFlags.Static)!;
		bool BothOn() => hpBot.Cfg.SpendPoints && GamerFarm.Modules.PointsLedger.Approved(hpBot) && GamerFarm.Core.Switches.SpareOn(hpBot.Cfg, hpBot.Name);

		// Approved through the popup, like reap's.
		GamerFarm.Core.Switches.Set(hpBot, GamerFarm.Core.Switches.Points, true);
		GamerFarm.Core.Switches.Set(hpBot, GamerFarm.Core.Switches.Spare, true);
		bool approved = BothOn();

		// Off and on again from the dashboard...
		hpSave.Invoke(null, [hpBot, new System.Text.Json.Nodes.JsonObject { ["LegitMode"] = false }, hpWeb]);
		bool afterPageOff = BothOn() && !hpBot.Cfg.LegitMode;
		hpSave.Invoke(null, [hpBot, new System.Text.Json.Nodes.JsonObject { ["LegitMode"] = true }, hpWeb]);
		bool afterPageOn = BothOn() && hpBot.Cfg.LegitMode;

		// ...and from the console.
		await Commands.RunAsync(hpMgr, "set hp-acct LegitMode false");
		await Commands.RunAsync(hpMgr, "set hp-acct LegitMode true");
		bool afterConsole = BothOn() && hpBot.Cfg.LegitMode && (GamerFarm.Config.ConfigStore.LoadBot(hpBot.Name) is { SpendPoints: true, SpareItems: true, LegitMode: true });
		Check("human mode: switched off and on again - on the dashboard or the console - approved Steam Points and Spare items stay on, go-ahead and all",
			approved && afterPageOff && afterPageOn && afterConsole, $"{approved} {afterPageOff} {afterPageOn} {afterConsole}");

		// The plain rule, on a config alone: neither direction changes them; the other mode-linked defaults still follow.
		var hpOn = new GamerFarm.Config.BotConfig { SpendPoints = true, SpareItems = true, OpenBoosterPacks = 1 };
		hpOn.LegitMode = true;
		GamerFarm.Config.Settings.ApplyLegitMode(hpOn, wasLegit: false);
		var hpOff = new GamerFarm.Config.BotConfig { SpendPoints = false, LegitMode = true };
		hpOff.LegitMode = false;
		GamerFarm.Config.Settings.ApplyLegitMode(hpOff, wasLegit: true);
		Check("human mode: turning it on or off never changes Steam Points or Spare items (packs and the multiplayer skip still follow it)",
			hpOn.SpendPoints && hpOn.SpareItems && !hpOff.SpendPoints && (hpOn.OpenBoosterPacks == 0) && hpOn.AchievementSkipMultiplayer && !hpOff.AchievementSkipMultiplayer);
	} finally {
		await hpBot.DisposeAsync();
		GamerFarm.Config.Live.Global = hpLiveWas;
		GamerFarm.Log.Suppressed = hpWasSuppressed;
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		GamerFarm.Modules.PointsLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.UseRoot(hpRealRoot);

		TestTemp.Gone(hpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.2: Open in Steam ──
internal static async Task Block265Async() {
	const string vdf = """
		"users"
		{
			"76561190000000001"
			{
				"AccountName"		"owner"
				"PersonaName"		"Owner"
				"RememberPassword"		"1"
				"AllowAutoLogin"		"1"
				"MostRecent"		"1"
				"Timestamp"		"1700000000"
			}
			"76561190000000002"
			{
				"AccountName"		"farmer_login"
				"PersonaName"		"Farmer"
				"RememberPassword"		"1"
				"MostRecent"		"0"
				"Timestamp"		"1699000000"
			}
			"76561190000000003"
			{
				"AccountName"		"noremember"
				"PersonaName"		"NoRemember"
				"RememberPassword"		"0"
				"MostRecent"		"0"
				"Timestamp"		"1698000000"
			}
		}
		""";

	// The parser round-trips and finds a block's fields.
	GamerFarm.Core.SteamVdf soParsed = GamerFarm.Core.SteamVdf.Parse(vdf);
	GamerFarm.Core.SteamVdf? soUsers = soParsed.Child("users");
	Check("steam open: vdf parses the users block", soUsers is { IsMap: true } && (soUsers.Children.Count == 3));
	Check("steam open: vdf reads an account's name", soUsers?.Children[1].Value.Leaf("AccountName") == "farmer_login");
	Check("steam open: vdf round-trips (re-parses to the same names)",
		GamerFarm.Core.SteamVdf.Parse(soParsed.Serialize()).Child("users")?.Children[0].Value.Leaf("AccountName") == "owner");

	// The account is found by the login name, never by the gamer.farm account name (here deliberately different).
	var soReady = new GamerFarm.Core.SteamOpen.Inputs(vdf, "owner", true, 0, true);
	GamerFarm.Core.SteamOpen.Plan soPlan = GamerFarm.Core.SteamOpen.Decide("farmer_login", 0, soReady);
	Check("steam open: a remembered account gives an OK plan", soPlan.Code == GamerFarm.Core.SteamOpen.Ok);
	Check("steam open: the plan points auto-login at the real login name, not the gamer.farm name", soPlan.NewAutoLoginUser == "farmer_login");

	// By the SteamID64 (the block's own key), even when the login name typed doesn't match any account's name.
	GamerFarm.Core.SteamOpen.Plan soById = GamerFarm.Core.SteamOpen.Decide("not-the-login-name", 76561190000000002UL, soReady);
	Check("steam open: an account is found by its SteamID64 first, not by its name", (soById.Code == GamerFarm.Core.SteamOpen.Ok) && (soById.NewAutoLoginUser == "farmer_login"));
	GamerFarm.Core.SteamOpen.Plan soUnknownLogin = GamerFarm.Core.SteamOpen.Decide("not-the-login-name", 0, soReady);
	Check("steam open: a login Steam doesn't remember (no SteamID match) opens Steam's sign-in for that login, the saved accounts untouched",
		(soUnknownLogin.Code == GamerFarm.Core.SteamOpen.SignIn) && (soUnknownLogin.NewVdf == null) && (soUnknownLogin.NewAutoLoginUser == "not-the-login-name"));

	GamerFarm.Core.SteamVdf soAfter = GamerFarm.Core.SteamVdf.Parse(soPlan.NewVdf ?? "");
	GamerFarm.Core.SteamVdf? soOwner = soAfter.Child("users")?.Children[0].Value;
	GamerFarm.Core.SteamVdf? soFarmer = soAfter.Child("users")?.Children[1].Value;
	Check("steam open: the chosen account becomes most-recent and auto-login",
		(soFarmer?.Leaf("MostRecent") == "1") && (soFarmer?.Leaf("AllowAutoLogin") == "1"));
	Check("steam open: RememberPassword is never written - the owner's own choice stands (left at 1 here)",
		(soFarmer?.Leaf("RememberPassword") == "1") && !(soPlan.NewVdf ?? "").Contains("\"RememberPassword\"\t\t\"1\"\n\t\t\t\"RememberPassword\"", StringComparison.Ordinal));
	Check("steam open: every other account only has MostRecent cleared - its name and remembered flag are untouched",
		(soOwner?.Leaf("MostRecent") == "0") && (soOwner?.Leaf("AccountName") == "owner") && (soOwner?.Leaf("RememberPassword") == "1"));

	// finding 5: an account whose password the client does NOT remember (RememberPassword 0) is not really remembered.
	GamerFarm.Core.SteamOpen.Plan soNoPassword = GamerFarm.Core.SteamOpen.Decide("noremember", 76561190000000003UL, soReady);
	Check("steam open: an account with the password not saved opens Steam's sign-in - RememberPassword is never flipped on, the saved accounts untouched",
		(soNoPassword.Code == GamerFarm.Core.SteamOpen.SignIn) && (soNoPassword.NewVdf == null) && (soNoPassword.NewAutoLoginUser == "noremember"));

	// Decide: the refusals, each changing nothing.
	Check("steam open: an account the client doesn't remember opens Steam's sign-in", GamerFarm.Core.SteamOpen.Decide("stranger", 0, soReady).Code == GamerFarm.Core.SteamOpen.SignIn);
	Check("steam open: no Steam installed is refused", GamerFarm.Core.SteamOpen.Decide("farmer_login", 0, soReady with { SteamInstalled = false }).Code == GamerFarm.Core.SteamOpen.NoSteam);
	Check("steam open: a game running in the client is refused", GamerFarm.Core.SteamOpen.Decide("farmer_login", 0, soReady with { RunningAppId = 730 }).Code == GamerFarm.Core.SteamOpen.GameRunning);
	Check("steam open: no saved-accounts file opens Steam's sign-in", GamerFarm.Core.SteamOpen.Decide("farmer_login", 0, soReady with { VdfText = null }).Code == GamerFarm.Core.SteamOpen.SignIn);
	Check("steam open: an unreadable saved-accounts file opens Steam's sign-in and leaves the file alone, not thrown",
		GamerFarm.Core.SteamOpen.Decide("farmer_login", 0, soReady with { VdfText = "not a vdf {{{" }) is { Code: GamerFarm.Core.SteamOpen.SignIn, NewVdf: null });

	// The outcome sentences name the account, and read plainly.
	Check("steam open: the OK message names the account", GamerFarm.Core.SteamOpen.Message(GamerFarm.Core.SteamOpen.Ok, "farmer").ToEnglish().Contains("farmer", StringComparison.Ordinal));
	Check("steam open: the not-remembered message names the account", GamerFarm.Core.SteamOpen.Message(GamerFarm.Core.SteamOpen.NotRemembered, "farmer").ToEnglish().Contains("farmer", StringComparison.Ordinal));
	Check("steam open: the steam-busy message says plainly to close a message box Steam shows, then try again",
		GamerFarm.Core.SteamOpen.Message(GamerFarm.Core.SteamOpen.SteamBusy, "farmer").ToEnglish() == "Steam wouldn't close - if it shows a message box, close it, then try again");
	Check("steam open: the backup-failed message says nothing was changed", GamerFarm.Core.SteamOpen.Message(GamerFarm.Core.SteamOpen.BackupFailed, "farmer").ToEnglish().Contains("nothing was changed", StringComparison.Ordinal));

	// finding 6: a value we don't edit round-trips byte for byte - an unknown escape keeps its backslash, a literal "\n"
	// stays two characters, not a newline - while a value we set is escaped fresh.
	const string soRaw = "\"users\"\n{\n\t\"1\"\n\t{\n\t\t\"AccountName\"\t\t\"od\\d\\name\"\n\t\t\"RememberPassword\"\t\t\"1\"\n\t\t\"PersonaName\"\t\t\"line\\nbreak\"\n\t}\n}\n";
	GamerFarm.Core.SteamVdf soRawParsed = GamerFarm.Core.SteamVdf.Parse(soRaw);
	Check("steam vdf: an unedited value round-trips with its exact escapes", soRawParsed.Serialize() == soRaw, soRawParsed.Serialize());
	GamerFarm.Core.SteamVdf? soRawUser = soRawParsed.Child("users")?.Child("1");
	soRawUser?.SetLeaf("MostRecent", "1");
	string soRawOut = soRawParsed.Serialize();
	Check("steam vdf: the untouched values keep their raw text after another value is set",
		soRawOut.Contains("\"od\\d\\name\"", StringComparison.Ordinal) && soRawOut.Contains("\"line\\nbreak\"", StringComparison.Ordinal) && soRawOut.Contains("\"MostRecent\"\t\t\"1\"", StringComparison.Ordinal), soRawOut);

	// finding 2 + 4: the attempt does things in the safe order, and backs out if Steam won't close or the backup fails.
	var soGoodPlan = new GamerFarm.Core.SteamOpen.Plan(GamerFarm.Core.SteamOpen.Ok, "x", "farmer_login");
	{
		var steps = new List<string>();
		var okOps = new GamerFarm.Core.SteamOpen.Ops(
			Running: () => true,
			CloseAndWait: () => { steps.Add("close"); return Task.FromResult(true); },
			Backup: _ => { steps.Add("backup"); return true; },
			Write: _ => steps.Add("write"),
			Start: () => steps.Add("start"));
		string soApplied = (await GamerFarm.Core.SteamOpen.ApplyAsync(soGoodPlan, okOps)).Code;
		Check("steam open: the attempt closes, backs up, writes, then starts - in that order",
			(soApplied == GamerFarm.Core.SteamOpen.Ok) && steps.SequenceEqual(["close", "backup", "write", "start"]), string.Join(",", steps));
	}
	{
		var steps = new List<string>();
		var busyOps = new GamerFarm.Core.SteamOpen.Ops(
			Running: () => true,
			CloseAndWait: () => { steps.Add("close"); return Task.FromResult(false); },
			Backup: _ => { steps.Add("backup"); return true; },
			Write: _ => steps.Add("write"),
			Start: () => steps.Add("start"));
		string soBusy = (await GamerFarm.Core.SteamOpen.ApplyAsync(soGoodPlan, busyOps)).Code;
		Check("steam open: Steam won't close - nothing is backed up, written or started, and it says steam-busy",
			(soBusy == GamerFarm.Core.SteamOpen.SteamBusy) && steps.SequenceEqual(["close"]), string.Join(",", steps));
	}
	{
		var steps = new List<string>();
		var backupFailOps = new GamerFarm.Core.SteamOpen.Ops(
			Running: () => true,
			CloseAndWait: () => { steps.Add("close"); return Task.FromResult(true); },
			Backup: _ => { steps.Add("backup"); return false; },
			Write: _ => steps.Add("write"),
			Start: () => steps.Add("start"));
		string soBackup = (await GamerFarm.Core.SteamOpen.ApplyAsync(soGoodPlan, backupFailOps)).Code;
		Check("steam open: a failed backup stops the change - nothing is written or started, and it says backup-failed",
			(soBackup == GamerFarm.Core.SteamOpen.BackupFailed) && steps.SequenceEqual(["close", "backup"]), string.Join(",", steps));
	}

	// The go-ahead lives outside the settings: the switch and Settle keep the two the same, as spare items do.
	string soRealRoot = GamerFarm.Config.ConfigStore.Root;
	string soTmpRoot = Path.Combine(Path.GetTempPath(), "nf-steamopen-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(soTmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(soTmpRoot);
	GamerFarm.Core.SteamOpenLedger.ForgetLoaded();

	try {
		var soCfg = new GamerFarm.Config.BotConfig { SteamOpenButton = true };
		Check("steam open: on in settings without its go-ahead does NOT count as on", !GamerFarm.Core.SteamOpen.On(soCfg, "farmer"));

		GamerFarm.Core.SteamOpenLedger soLed = GamerFarm.Core.SteamOpenLedger.Load("farmer");
		soLed.Approved = true;
		soLed.Save();
		Check("steam open: on in settings with its go-ahead counts as on", GamerFarm.Core.SteamOpen.On(soCfg, "farmer"));

		// A settings file that says on, with no go-ahead (a backup soCopied from another PC): Settle puts it back off.
		GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
		var soCopied = new GamerFarm.Config.BotConfig { SteamOpenButton = true };
		bool soChanged = GamerFarm.Core.Switches.Settle(soCopied, "nobody");
		Check("steam open: Settle turns off a button that has no go-ahead", soChanged && !soCopied.SteamOpenButton);

		// Off in settings clears any soStale go-ahead.
		GamerFarm.Core.SteamOpenLedger soStale = GamerFarm.Core.SteamOpenLedger.Load("farmer2");
		soStale.Approved = true;
		soStale.Save();
		GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
		var soOffCfg = new GamerFarm.Config.BotConfig { SteamOpenButton = false };
		GamerFarm.Core.Switches.Settle(soOffCfg, "farmer2");
		GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
		Check("steam open: Settle clears a go-ahead left behind when the button is off", !GamerFarm.Core.SteamOpenLedger.Load("farmer2").Approved);

		// An account with the button off: pressing it (dashboard, window or 'steam open') is refused, and nothing is touched.
		var soMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var soBot = new GamerFarm.Core.Bot("so-acct", new GamerFarm.Config.BotConfig());
		var soBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(soMgr)!;
		soBots[soBot.Name] = soBot;
		GamerFarm.Config.ConfigStore.SaveBot(soBot.Name, soBot.Cfg);
		bool soWasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		// finding 9: the checks read Steam through an injected fake, never the real registry or Steam folder.
		GamerFarm.Core.SteamOpen.ReaderForTests = () => new GamerFarm.Core.SteamOpen.Inputs(null, null, false, 0, false);

		try {
			// With the fake reader saying no Steam, a look is harmless and never touches the PC.
			Check("steam open: the preview reads through the injected fake, not the real PC", !GamerFarm.Core.SteamOpen.Look(soBot).SteamFound);

			(string soCode, _) = await GamerFarm.Core.SteamOpen.OpenAsync(soBot);
			Check("steam open: the button off - pressing it is refused before anything on the PC is read or changed", soCode == GamerFarm.Core.SteamOpen.Off, soCode);

			string soOpenReply = await Commands.RunAsync(soMgr, "steam open so-acct");
			Check("steam open: 'steam open' with the button off says to turn it on first", soOpenReply.Contains("isn't turned on", StringComparison.Ordinal), soOpenReply);

			// 'set' can't switch it on behind the preview: it answers with the preview and leaves it off.
			string soSet = await Commands.RunAsync(soMgr, "set so-acct SteamOpenButton on");
			Check("steam open: 'set <account> SteamOpenButton on' only shows the preview - it stays off until 'steam on'",
				!GamerFarm.Core.SteamOpen.On(soBot.Cfg, soBot.Name) && soSet.Contains("steam on so-acct", StringComparison.Ordinal), soSet);

			await Commands.RunAsync(soMgr, "steam on so-acct");
			bool soOnNow = GamerFarm.Core.SteamOpen.On(soBot.Cfg, soBot.Name) && (GamerFarm.Config.ConfigStore.LoadBot(soBot.Name)?.SteamOpenButton == true);
			await Commands.RunAsync(soMgr, "steam off so-acct");
			bool soOffNow = !GamerFarm.Core.SteamOpen.On(soBot.Cfg, soBot.Name) && !GamerFarm.Core.SteamOpenLedger.Load(soBot.Name).Approved;
			Check("steam open: 'steam on' turns the button on (setting and go-ahead, saved); 'steam off' clears both", soOnNow && soOffNow, $"{soOnNow} {soOffNow}");

			Check("steam open: never from Steam chat - it signs this PC's Steam app in", Commands.SteamChatRefuses("steam"));
			Check("steam open: off by default on a new account", !new GamerFarm.Config.BotConfig().SteamOpenButton);
		} finally {
			GamerFarm.Core.SteamOpen.ReaderForTests = null;
			GamerFarm.Log.Suppressed = soWasSuppressed;
			await soBot.DisposeAsync();
		}
	} finally {
		GamerFarm.Core.SteamOpen.ReaderForTests = null;
		GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.UseRoot(soRealRoot);

		TestTemp.Gone(soTmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.2: buying cards and the cheapest full sets ──
internal static async Task Block266Async() {
	string bcRealRoot = GamerFarm.Config.ConfigStore.Root;
	string bcRoot = Path.Combine(Path.GetTempPath(), "nf-buy-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(bcRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(bcRoot);
	bool bcWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	string bcRepo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
	string BcSrc(string rel) => File.ReadAllText(Path.Combine(bcRepo, rel)).Replace("\r\n", "\n");

	try {
		// ── off by default, everywhere ──
		var bcRobot = new GamerFarm.Config.BotConfig();
		var bcHuman = new GamerFarm.Config.BotConfig { LegitMode = true };
		GamerFarm.Config.Settings.ApplyLegitMode(bcHuman, wasLegit: false);
		var bcOld = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"LegitMode\":true,\"CraftBadges\":true}")!;
		Check("buying cards: off by default on every account, and a file from before 1.8.2 doesn't buy - full sets on, for when it's turned on",
			new[] { bcRobot, bcHuman, bcOld }.All(static c => !c.BuyCards && c.BuyFullSets));
		Check("buying cards: limits 1.50 a day and 8.00 a week, a look every 12 hours",
			(bcRobot.BuyDailyLimit == 1.50f) && (bcRobot.BuyWeeklyLimit == 8.00f) && (bcRobot.BuyCheckHours == 12));
		string[] bcNames = ["BuyCards", "BuyFullSets", "BuyDailyLimit", "BuyWeeklyLimit", "BuyCheckHours"];
		var bcDefs = bcNames.Select(static n => GamerFarm.Config.Settings.FindBot(n)).ToList();
		Check("buying cards: its settings are in their own part, explained, the switch and its money limits on the basic page",
			bcDefs.All(d => (d != null) && (d.Part == "Buying cards") && (d.Tooltip.Length > 40) && (d.Advanced == (d.Name is not ("BuyCards" or "BuyFullSets" or "BuyDailyLimit" or "BuyWeeklyLimit"))))
			&& bcDefs.Where(static d => d!.Name != "BuyCards").All(static d => d!.ShowWhen == "BuyCards=true"));

		// ── reading Steam's answers (as the market gave them, October 2026) ──
		var bcBook = GamerFarm.Modules.CardMarket.ParseBook("{\"data\":{\"success\":true,\"data\":{\"amtMaxBuyOrder\":4,\"amtMinSellOrder\":5,\"eCurrency\":20,\"cBuyOrders\":24948,\"cSellOrders\":154088,\"rgCompactBuyOrders\":[4,3805,3,21143],\"rgCompactSellOrders\":[5,39,6,248,7,47656]}}}");
		Check("market: an orderbook answer gives the cheapest price, its currency and how many are listed",
			bcBook is { Lowest: 5, Currency: 20, Listings: 154088, Second: 5, Dumped: false }, $"{bcBook}");
		var bcDump = GamerFarm.Modules.CardMarket.ParseBook("{\"data\":{\"success\":true,\"data\":{\"amtMinSellOrder\":3,\"eCurrency\":1,\"cSellOrders\":51,\"rgCompactSellOrders\":[3,1,10,50]}}}");
		var bcClose = GamerFarm.Modules.CardMarket.ParseBook("{\"data\":{\"success\":true,\"data\":{\"amtMinSellOrder\":3,\"eCurrency\":1,\"cSellOrders\":51,\"rgCompactSellOrders\":[3,1,4,50]}}}");
		Check("market: one lone listing far under the rest is a dump; 3 then 4 is not",
			(bcDump is { Lowest: 3, Second: 10, Dumped: true }) && (bcClose is { Dumped: false }), $"{bcDump} {bcClose}");
		Check("market: nobody selling is a price of 0; not an answer is null",
			(GamerFarm.Modules.CardMarket.ParseBook("{\"data\":{\"success\":true,\"data\":{\"amtMinSellOrder\":0,\"eCurrency\":1,\"cSellOrders\":0,\"rgCompactSellOrders\":[]}}}") is { Lowest: 0, Listings: 0 })
			&& (GamerFarm.Modules.CardMarket.ParseBook("<!DOCTYPE html>") == null) && (GamerFarm.Modules.CardMarket.ParseBook("{\"data\":{\"success\":false}}") == null));
		var bcWallet = GamerFarm.Modules.CardMarket.ParseWallet("{\"wallet_info\":{\"wallet_currency\":20,\"wallet_balance\":\"1234\",\"wallet_fee_percent\":\"0.05\"},\"country_code\":\"CA\",\"require_billing_info\":false,\"confirmation_type\":2}");
		Check("market: the wallet answer gives the balance, the currency and how purchases are confirmed",
			bcWallet is { Balance: 1234, Currency: 20, NeedsBilling: false, Confirm: 2 }, $"{bcWallet}");
		Check("market: a sign-in page is no wallet", GamerFarm.Modules.CardMarket.ParseWallet("<!DOCTYPE html><title>Steam Community :: Error</title>") == null);

		var bcPlaced = GamerFarm.Core.SteamCardMarket.ReadOrder("{\"success\":1,\"buy_orderid\":\"7071138734\"}");
		var bcConfirm = GamerFarm.Core.SteamCardMarket.ReadOrder("{\"success\":22,\"need_confirmation\":true,\"confirmation\":{\"confirmation_id\":\"15544087251\"}}");
		var bcNo = GamerFarm.Core.SteamCardMarket.ReadOrder("{\"success\":29,\"message\":\"You already have an active buy order for this item.\"}");
		Check("buy order: placed, wanting a confirmation, or turned down with Steam's reason",
			(bcPlaced.Kind == GamerFarm.Core.SteamCardMarket.OrderKind.Placed) && (bcPlaced.Id == "7071138734")
			&& (bcConfirm.Kind == GamerFarm.Core.SteamCardMarket.OrderKind.Confirm) && (bcConfirm.Id == null) && (bcConfirm.Confirm == "15544087251")
			&& (bcNo.Kind == GamerFarm.Core.SteamCardMarket.OrderKind.Refused) && (bcNo.Id == null) && (bcNo.Confirm == null)
			&& bcNo.Message.Contains("active buy order", StringComparison.Ordinal));
		var bcStatus = GamerFarm.Core.SteamCardMarket.ReadStatus("{\"success\":1,\"active\":0,\"purchased\":1,\"quantity\":\"1\",\"quantity_remaining\":\"0\",\"purchases\":[{\"listingid\":\"1\",\"price_subtotal\":5,\"price_fee\":2}]}");
		var bcOpen = GamerFarm.Core.SteamCardMarket.ReadStatus("{\"success\":1,\"active\":1,\"purchased\":0,\"quantity\":\"1\",\"quantity_remaining\":\"1\",\"purchases\":[]}");
		Check("buy order: its status says what it bought and paid", (bcStatus is { Bought: 1, Paid: 7, Filled: true }) && (bcOpen is { Bought: 0, Active: 1, Gone: false }), $"{bcStatus} {bcOpen}");
		string bcMarketSrc = BcSrc("src/GamerFarm/Core/SteamCardMarket.cs") + BcSrc("src/GamerFarm/Core/SteamCardMarket.Actions.cs");
		Check("buy order: one card at a time, never left waiting on the market, and a confirmation is only ever this purchase's",
			bcMarketSrc.Contains("/market/cancelbuyorder/", StringComparison.Ordinal) && bcMarketSrc.Contains("[\"quantity\"] = \"1\"", StringComparison.Ordinal)
			&& bcMarketSrc.Contains("(i.Type == MarketPurchase) && (i.CreatorId == creatorId)", StringComparison.Ordinal));

		// ── the plan, against a fake market ──
		var bcNow = DateTime.UtcNow;
		GamerFarm.Modules.CardSet BcSet(uint app, string game, int size) {
			var cards = Enumerable.Range(1, size).Select(i => $"{app}-Card {i}").ToList();
			return new GamerFarm.Modules.CardSet(app, game, cards, cards.ToDictionary(static c => c, static _ => 5));
		}
		FakeCardMarket BcMarket() {
			var m = new FakeCardMarket();
			// app 100: 4 of 5 held (1 missing); app 200: 2 of 5 held (3 missing); app 300: its badge at level 5.
			m.Sets[100] = BcSet(100, "Hundred", 5);
			m.Sets[200] = BcSet(200, "Two Hundred", 5);
			m.Sets[300] = BcSet(300, "Maxed", 5);
			m.Held[100] = new() { ["100-Card 1"] = 1, ["100-Card 2"] = 1, ["100-Card 3"] = 1, ["100-Card 4"] = 1 };
			m.Held[200] = new() { ["200-Card 1"] = 1, ["200-Card 2"] = 2 };
			m.Held[300] = new() { ["300-Card 1"] = 1 };
			m.Levels[300] = 5;
			m.Levels[100] = 2;
			foreach (uint a in new uint[] { 100, 200, 300 }) {
				foreach (string c in m.Sets[a].Cards) {
					m.Books[c] = FakeCardMarket.B(a == 100 ? 9 : 4);
				}
			}
			return m;
		}
		async Task<GamerFarm.Modules.BuyPlan> BcPlan(GamerFarm.Config.BotConfig cfg, FakeCardMarket m, GamerFarm.Modules.ICardSwaps? swaps = null, GamerFarm.Modules.BuyLedger? ledger = null) =>
			await GamerFarm.Modules.BuyPlan.MakeAsync(cfg, m, swaps ?? GamerFarm.Modules.SwapCost.None,
				ledger ?? new GamerFarm.Modules.BuyLedger(Path.Combine(bcRoot, "config", "state", "buy-" + Guid.NewGuid().ToString("N") + ".json")), null, bcNow, CancellationToken.None);

		var bcP = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, BcMarket());
		Check("plan: the badge closest to its next level first, then the next - only the cards each is missing, at the cheapest price",
			(bcP.Steps.Count == 2) && (bcP.Steps[0].App == 100) && (bcP.Steps[0].Cards.Single().Hash == "100-Card 5") && (bcP.Steps[0].Cost == 9)
			&& (bcP.Steps[1].App == 200) && bcP.Steps[1].Cards.Select(static c => c.Hash).SequenceEqual(["200-Card 3", "200-Card 4", "200-Card 5"]) && (bcP.Steps[1].Cost == 12),
			string.Join(" | ", bcP.Steps.Select(static s => $"{s.App}:{string.Join(",", s.Cards.Select(static c => c.Hash))}={s.Cost}")) + " " + string.Join("; ", bcP.Notes));
		Check("plan: from which level, XP for the money, in the wallet's currency", (bcP.Steps[0].Level == 2) && (bcP.Steps[0].XpPerUnit == 1111) && (bcP.Currency == 20));
		Check("plan: never a badge already at level 5", bcP.Steps.All(static s => s.App != 300));

		// ── buying booster packs instead of cards ("Buy booster packs when they're cheaper", 1.9.0) ──
		// app 100 (5 cards) misses one card at 9. A pack at 3 is 3 random cards of the 5: it brings the missing one with
		// 1 - 0.8^3 = 48.8%, so one pack and the card bought afterwards 51.2% of the time is about 3 + 4.6 = 7.6 - a tenth
		// and more under the card's 9. A pack at 4 is about 8.6: not a tenth cheaper, so the card.
		var bcPackHash = GamerFarm.Modules.GemsChoice.PackHash(100, "Hundred");
		var bcPack = BcMarket();
		bcPack.Books[bcPackHash] = FakeCardMarket.B(3);
		var bcPackPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true }, bcPack);
		Check("plan buying packs: one pack that's expected to come out a tenth cheaper replaces the card - spending the pack now, ranked at the pack and the card it may leave",
			(bcPackPlan.Steps.Count == 2) && bcPackPlan.Steps[0] is { IsPack: true, Packs: 1, PackCents: 3, Cost: 3, LevelCost: 8, Straight: 9 } && (bcPackPlan.Steps[0].Cards.Single().Hash == "100-Card 5")
			&& !bcPackPlan.Steps[1].IsPack && bcPackPlan.Notes.Any(static n => n.Contains("booster packs instead", StringComparison.Ordinal)),
			string.Join(" | ", bcPackPlan.Steps.Select(static s => $"{s.App} pack={s.IsPack}x{s.Packs}@{s.Cost}/{s.LevelCost}")) + " " + string.Join("; ", bcPackPlan.Notes));
		Check("plan buying packs: off by default - no substitution", bcP.Steps.All(static s => !s.IsPack) && !new GamerFarm.Config.BotConfig().BuyBooster);
		var bcNoPack = BcMarket();   // no booster priced for it
		var bcNoPackPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true }, bcNoPack);
		Check("plan buying packs: no booster on the market - the cards are bought as before, and the look isn't cut short",
			bcNoPackPlan.Steps.All(static s => !s.IsPack) && (bcNoPackPlan.Steps.Count == 2) && !bcNoPackPlan.Short, string.Join("; ", bcNoPackPlan.Notes));
		var bcCloseMarket = BcMarket();
		bcCloseMarket.Books[bcPackHash] = FakeCardMarket.B(4);   // about 8.6 against 9 - cheaper, but not by a tenth
		Check("plan buying packs: a pack only a little cheaper than the cards (under a tenth) is not bought",
			(await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true }, bcCloseMarket)).Steps.All(static s => !s.IsPack));
		var bcPackOtherMoney = BcMarket();
		bcPackOtherMoney.Books[bcPackHash] = new GamerFarm.Modules.CardMarket.Book(3, 1, 10, [(3, 10)]);   // in US dollars, the wallet is CAD
		var bcPackOtherPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true }, bcPackOtherMoney);
		Check("plan buying packs: a pack priced in another currency than the wallet's is never weighed - the cards, and the look carries on",
			bcPackOtherPlan.Steps.All(static s => !s.IsPack) && (bcPackOtherPlan.Steps.Count == 2) && !bcPackOtherPlan.Short
			&& bcPackOtherPlan.Skipped.Any(static s => s.Contains("not the wallet's", StringComparison.Ordinal)), string.Join("; ", bcPackOtherPlan.Skipped));

		var bcTight = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyDailyLimit = 0.10f }, BcMarket());
		Check("plan: a set that costs more than a day's limit is passed over, and said",
			(bcTight.Steps.Count == 1) && (bcTight.Steps[0].App == 100) && bcTight.Notes.Any(static n => n.Contains("Two Hundred", StringComparison.Ordinal) && n.Contains("a day's limit", StringComparison.Ordinal)),
			string.Join("; ", bcTight.Notes));
		var bcPoor = BcMarket();
		bcPoor.Wallet = new GamerFarm.Modules.CardMarket.Wallet(12, 20, false, 0);
		var bcPoorPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, bcPoor);
		Check("plan: never more than the wallet holds - the next set that doesn't fit stops the plan",
			(bcPoorPlan.Steps.Count == 1) && (bcPoorPlan.Steps[0].App == 100) && (bcPoorPlan.Room == 12) && bcPoorPlan.Notes.Any(static n => n.Contains("wallet", StringComparison.Ordinal)),
			string.Join("; ", bcPoorPlan.Notes));
		var bcKeepMarket = BcMarket();
		bcKeepMarket.Wallet = new GamerFarm.Modules.CardMarket.Wallet(100, 20, false, 0);
		var bcKeepPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyKeepInWallet = 0.88f }, bcKeepMarket);
		var bcKeepAll = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyKeepInWallet = 5f }, bcKeepMarket);
		Check("plan 1.8.5: \"Always keep in the wallet\" is never spent - 1.00 in it with 0.88 kept leaves 0.12; keeping more than it holds buys nothing",
			(bcKeepPlan.Keep == 88) && (bcKeepPlan.Room == 12) && (bcKeepPlan.Steps.Count == 1) && (bcKeepAll.Room == 0) && (bcKeepAll.Steps.Count == 0)
			&& (GamerFarm.Modules.BuyPlan.KeepCents(new GamerFarm.Config.BotConfig()) == 0), $"{bcKeepPlan.Room} / {bcKeepAll.Room}");
		var bcSpentLedger = new GamerFarm.Modules.BuyLedger(Path.Combine(bcRoot, "config", "state", "buy-spent.json"));
		bcSpentLedger.Add(new GamerFarm.Modules.BuyLedger.Entry(DateTime.UtcNow.AddHours(-2), 145, 20, 1, "x"));
		var bcSpentPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, BcMarket(), ledger: bcSpentLedger);
		Check("plan: what was spent in the last day counts - 1.45 of 1.50 spent leaves room for nothing at 0.09",
			(bcSpentPlan.Steps.Count == 0) && (bcSpentPlan.Room == 5) && (bcSpentPlan.DaySpent == 145), $"{bcSpentPlan.Room} {string.Join("; ", bcSpentPlan.Notes)}");
		var bcWeekLedger = new GamerFarm.Modules.BuyLedger(Path.Combine(bcRoot, "config", "state", "buy-week.json"));
		bcWeekLedger.Add(new GamerFarm.Modules.BuyLedger.Entry(DateTime.UtcNow.AddDays(-3), 795, 20, 1, "x"));
		var bcWeekPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, BcMarket(), ledger: bcWeekLedger);
		Check("plan: and what was spent in the last 7 days - 7.95 of 8.00 leaves 0.05", (bcWeekPlan.Room == 5) && (bcWeekPlan.Steps.Count == 0), $"{bcWeekPlan.Room}");
		var bcZero = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyWeeklyLimit = 0 }, BcMarket());
		Check("plan: a week's limit of 0 buys nothing", bcZero.Steps.Count == 0);
		string bcBadLedger = Path.Combine(bcRoot, "config", "state", "buy-broken.json");
		File.WriteAllText(bcBadLedger, "{not json");
		Check("plan: a spending list that can't be read counts as everything already spent", new GamerFarm.Modules.BuyLedger(bcBadLedger).SpentSince(DateTime.UtcNow.AddDays(-1)) > 1_000_000);

		var bcGone = BcMarket();
		bcGone.Books["100-Card 5"] = FakeCardMarket.B(0, 0);
		var bcGonePlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, bcGone);
		Check("plan: a set with a card nobody is selling isn't started - never part of a set",
			bcGonePlan.Steps.All(static s => s.App != 100) && bcGonePlan.Notes.Any(static n => n.Contains("nobody is selling Card 5", StringComparison.Ordinal)), string.Join("; ", bcGonePlan.Notes));
		var bcOtherMoney = BcMarket();
		bcOtherMoney.Books["100-Card 5"] = new GamerFarm.Modules.CardMarket.Book(9, 1, 10, [(9, 10)]);
		var bcOtherPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, bcOtherMoney);
		Check("plan: a price in another currency than the wallet's is never planned on",
			(bcOtherPlan.Steps.Count == 0) && bcOtherPlan.Notes.Any(static n => n.Contains("not the wallet's CAD", StringComparison.Ordinal)), string.Join("; ", bcOtherPlan.Notes));
		var bcSwapPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, BcMarket(), new FakeCardSwaps { Cost = 1 });
		Check("plan: a card a swap would bring for less waits for the swap, and so does its set",
			(bcSwapPlan.Steps.Count == 0) && bcSwapPlan.Notes.Any(static n => n.Contains("waiting for a card swap", StringComparison.Ordinal)));
		var bcDearSwap = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, BcMarket(), new FakeCardSwaps { Cost = 500 });
		Check("plan: a swap dearer than buying - bought", bcDearSwap.Steps.Count == 2);
		Check("plan: no account to swap for - no swap is on offer", (await GamerFarm.Modules.SwapCost.Current.SwapCostAsync(null, 1, "1-a", CancellationToken.None)) == null);
		var bcBlind = BcMarket();
		bcBlind.Wallet = null;
		Check("plan: no wallet read, no plan", (await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, bcBlind)).Problem.Length > 0);
		var bcEmail = BcMarket();
		bcEmail.Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 1);
		var bcBilling = BcMarket();
		bcBilling.Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, true, 0);
		Check("plan: purchases Steam wants confirmed by email, or billing details first, are said plainly",
			(await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, bcEmail)).Blocked.Contains("email", StringComparison.Ordinal)
			&& (await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true }, bcBilling)).Blocked.Contains("billing", StringComparison.Ordinal));

		// ── the cheapest full sets ──
		FakeCardMarket BcFull() {
			var m = BcMarket();
			m.Cheapest.AddRange([400, 500, 600, 100]);
			m.Sets[400] = BcSet(400, "Thin", 3);
			m.Sets[500] = BcSet(500, "Dumped", 3);
			m.Sets[600] = BcSet(600, "Steady", 3);
			foreach (string c in m.Sets[400].Cards) { m.Books[c] = FakeCardMarket.B(2); }
			foreach (string c in m.Sets[500].Cards) { m.Books[c] = FakeCardMarket.B(2); }
			foreach (string c in m.Sets[600].Cards) { m.Books[c] = FakeCardMarket.B(3); }
			m.Books["400-Card 2"] = FakeCardMarket.B(2, 1);
			m.Books["500-Card 3"] = new GamerFarm.Modules.CardMarket.Book(1, 20, 40, [(1, 1), (9, 39)]);
			return m;
		}
		var bcFullOff = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = false }, BcFull());
		Check("full sets: off - only badges it has started", bcFullOff.Steps.All(static s => !s.FullSet));
		var bcFullPlan = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5 }, BcFull());
		Check("full sets: ranked with the started badges by what the next level costs - at the same price, the started badge first",
			(bcFullPlan.Steps.Count == 3) && (bcFullPlan.Steps[0].App == 100) && (bcFullPlan.Steps[1].App == 600) && bcFullPlan.Steps[1].FullSet && (bcFullPlan.Steps[1].Cost == 9)
			&& (bcFullPlan.Steps[2].App == 200),
			string.Join(" | ", bcFullPlan.Steps.Select(static s => $"{s.App}:{s.Cost}")) + " " + string.Join("; ", bcFullPlan.Notes));
		Check("full sets: left out where a card has fewer than 2 listings, or one dumped listing makes it look cheaper",
			bcFullPlan.Notes.Any(static n => n.StartsWith("Thin: left out", StringComparison.Ordinal)) && bcFullPlan.Notes.Any(static n => n.StartsWith("Dumped: left out", StringComparison.Ordinal)),
			string.Join("; ", bcFullPlan.Notes));
		var bcFullCheap = BcFull();
		bcFullCheap.Cheapest.Clear();
		bcFullCheap.Cheapest.AddRange([600, 700]);
		bcFullCheap.Sets[700] = BcSet(700, "Cheaper", 4);
		foreach (string c in bcFullCheap.Sets[700].Cards) { bcFullCheap.Books[c] = FakeCardMarket.B(1); }
		var bcFullRanked = await BcPlan(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5, BuyMaxLevelPrice = 1 }, bcFullCheap);
		Check("full sets: ranked by what a badge level costs - the cheapest set first, within the same limits",
			bcFullRanked.Steps.Where(static s => s.FullSet).Select(static s => s.App).SequenceEqual([700u, 600u]),
			string.Join(" | ", bcFullRanked.Steps.Select(static s => $"{s.App}:{s.Cost}")));

		// ── the module: buys only when on, inside the limits, whole sets ──
		async Task<(GamerFarm.Modules.CardBuyer.Result Result, FakeCardMarket Market, GamerFarm.Core.Bot Bot, GamerFarm.Modules.CardBuyer Buyer)> BcLook(
			GamerFarm.Config.BotConfig cfg, GamerFarm.Modules.CardBuyer.Mode mode, bool on, Action<FakeCardMarket>? setup = null) {
			var bot = new GamerFarm.Core.Bot("bc-" + Guid.NewGuid().ToString("N")[..6], cfg);
			var m = BcMarket();
			setup?.Invoke(m);
			if (on) {
				GamerFarm.Core.Switches.Set(bot, GamerFarm.Core.Switches.Buy, true);
			}
			var buyer = new GamerFarm.Modules.CardBuyer(bot, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
			var result = await buyer.LookAsync(mode, CancellationToken.None);
			return (result, m, bot, buyer);
		}

		var bcPreview = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = true }, GamerFarm.Modules.CardBuyer.Mode.Preview, on: true);
		Check("module: a preview buys nothing, even with buying on", (bcPreview.Market.Bought.Count == 0) && (bcPreview.Result.Plan?.Steps.Count == 2));
		var bcOff = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = true }, GamerFarm.Modules.CardBuyer.Mode.Now, on: false);
		Check("module: while it's off, 'buy do' buys nothing and says so - before reading anything from the market",
			(bcOff.Market.Bought.Count == 0) && bcOff.Result.Problem.Contains("off", StringComparison.Ordinal) && bcOff.Result.Lasting && (bcOff.Market.Reads == 0) && (bcOff.Result.Plan == null));
		List<string> bcOffSaid = Commands.BuySaid(bcOff.Bot, GamerFarm.Modules.CardBuyer.Mode.Now, bcOff.Result);
		Check("module: the reply says it's off, without 'try again in a minute'",
			bcOffSaid.Any(static l => l.EndsWith(": buying cards is off", StringComparison.Ordinal)) && !bcOffSaid.Any(static l => l.Contains("try again", StringComparison.Ordinal)),
			string.Join(" | ", bcOffSaid));
		var bcNoCraft = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = false }, GamerFarm.Modules.CardBuyer.Mode.Now, on: true);
		Check("module: with badge crafting off nothing is bought - the cards would only sit there",
			(bcNoCraft.Market.Bought.Count == 0) && bcNoCraft.Result.Problem.Contains("Craft badges", StringComparison.Ordinal));
		var bcBuy = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = true }, GamerFarm.Modules.CardBuyer.Mode.Now, on: true);
		Check("module: on, it buys exactly the plan - each card once, at its price, the whole of each set",
			bcBuy.Market.Bought.SequenceEqual([("100-Card 5", 9L), ("200-Card 3", 4L), ("200-Card 4", 4L), ("200-Card 5", 4L)]) && (bcBuy.Result.Finished.Count == 2),
			string.Join(",", bcBuy.Market.Bought));
		Check("module: what it spent is written down, for the limits, and survives a restart",
			(bcBuy.Buyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-1)) == 21)
			&& (new GamerFarm.Modules.BuyLedger(Path.Combine(bcRoot, "config", "state", $"buy-{bcBuy.Bot.Name}.json")).SpentSince(DateTime.UtcNow.AddDays(-7)) == 21));
		bcBuy.Market.Bought.Clear();
		GamerFarm.Modules.CardBuyer.Result bcAgain = await bcBuy.Buyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
		Check("module: a second look counts what the first spent - only what's left of the day",
			(bcAgain.Plan!.DaySpent == 21) && (bcAgain.Plan.Room == 129) && (bcBuy.Market.Bought.Sum(static b => b.Price) <= 129), $"{bcAgain.Plan.Room} {string.Join(",", bcBuy.Market.Bought)}");

		var bcDearer = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = true }, GamerFarm.Modules.CardBuyer.Mode.Now, on: true,
			setup: m => m.AfterBookReads = (5, () => m.Books["100-Card 5"] = FakeCardMarket.B(15)));
		Check("module: each card's price is read again right before buying - dearer than planned, nothing bought",
			(bcDearer.Market.Bought.Count == 0) && bcDearer.Result.Problem.Contains("costs more than planned", StringComparison.Ordinal), bcDearer.Result.Problem);
		var bcCheaper = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = true }, GamerFarm.Modules.CardBuyer.Mode.Now, on: true,
			setup: m => m.AfterBookReads = (4, () => m.Books["100-Card 5"] = FakeCardMarket.B(6)));
		Check("module: cheaper by then - bought at the new price", bcCheaper.Market.Bought.FirstOrDefault() == ("100-Card 5", 6L), string.Join(",", bcCheaper.Market.Bought));
		var bcEmptied = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = true }, GamerFarm.Modules.CardBuyer.Mode.Now, on: true,
			setup: m => m.AfterBookReads = (4, () => m.Wallet = new GamerFarm.Modules.CardMarket.Wallet(3, 20, false, 0)));
		Check("module: the wallet is read again too - emptied in between, nothing bought", bcEmptied.Market.Bought.Count == 0, bcEmptied.Result.Problem);
		var bcMid = new GamerFarm.Core.Bot("bc-mid", new GamerFarm.Config.BotConfig { CraftBadges = true });
		GamerFarm.Core.Switches.Set(bcMid, GamerFarm.Core.Switches.Buy, true);
		var bcMidMarket = BcMarket();
		bcMidMarket.AfterBuys = (1, () => GamerFarm.Core.Switches.Set(bcMid, GamerFarm.Core.Switches.Buy, false));
		await new GamerFarm.Modules.CardBuyer(bcMid, bcMidMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
		Check("module: turned off while it buys - it stops before the next card", bcMidMarket.Bought.Count == 1, string.Join(",", bcMidMarket.Bought));
		var bcSilent = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = true }, GamerFarm.Modules.CardBuyer.Mode.Now, on: true,
			setup: m => m.Answer = GamerFarm.Modules.BuyResult.Unsure);
		Check("module: no answer from Steam - counted as spent, and it stops",
			(bcSilent.Market.Bought.Count == 1) && (bcSilent.Buyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-1)) == 9) && bcSilent.Buyer.Ledger.All.Single().Pending);
		var bcRefused = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = true }, GamerFarm.Modules.CardBuyer.Mode.Now, on: true,
			setup: m => m.Answer = GamerFarm.Modules.BuyResult.Refused);
		Check("module: turned down - nothing counted as spent, and said",
			(bcRefused.Buyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-1)) == 0) && bcRefused.Result.Problem.Contains("turned it down", StringComparison.Ordinal));
		var bcBlocked = await BcLook(new GamerFarm.Config.BotConfig { CraftBadges = true }, GamerFarm.Modules.CardBuyer.Mode.Now, on: true,
			setup: m => { m.Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 2); m.Answer = GamerFarm.Modules.BuyResult.Waiting; });
		Check("module: Steam wanting each purchase confirmed in the app, with no authenticator here - the first set is left for the phone, said plainly",
			(bcBlocked.Market.Bought.Count == 1) && (bcBlocked.Result.Waiting.Count == 1) && bcBlocked.Result.Problem.Contains("Steam app", StringComparison.Ordinal), bcBlocked.Result.Problem);

		// A human-mode account: only in its own day - just signed in, its wait hasn't run.
		var bcPerson = new GamerFarm.Core.Bot("bc-person", new GamerFarm.Config.BotConfig { LegitMode = true, CraftBadges = true, WakeDelayMinMinutes = 30, WakeDelayMaxMinutes = 30 });
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(bcPerson, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(bcPerson, DateTime.UtcNow);
		GamerFarm.Core.Switches.Set(bcPerson, GamerFarm.Core.Switches.Buy, true);
		var bcPersonMarket = BcMarket();
		var bcPersonResult = await new GamerFarm.Modules.CardBuyer(bcPerson, bcPersonMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
		Check("human mode: outside its day nothing is bought, by hand either", (bcPersonMarket.Bought.Count == 0) && bcPersonResult.Problem.StartsWith("not now", StringComparison.Ordinal), bcPersonResult.Problem);
		await bcPerson.DisposeAsync();
		string bcBuyerSrc = BcSrc("src/GamerFarm/Modules/CardBuyer.cs");
		Check("human mode: a few sets a look (\"Sets per look, human mode\"), spaced out",
			bcBuyerSrc.Contains("foreach (BuyStep step in plan.Steps.Take(SetsALook(Bot.Cfg))) {", StringComparison.Ordinal) && bcBuyerSrc.Contains("Gate.Space(30, 120)", StringComparison.Ordinal));
		Check("craft afterwards: a whole set bought makes badge crafting look soon",
			bcBuyerSrc.Contains("BotManager.ModuleOf<BadgeCraft>(Bot)?.LookSoon(setComplete: true, bought: true)", StringComparison.Ordinal));

		// ── the switch: on only through its preview ──
		var bcSw = new GamerFarm.Core.Bot("bc-switch", new GamerFarm.Config.BotConfig { BuyCards = true });
		bool bcSettled = GamerFarm.Core.Switches.Settle(bcSw.Cfg, bcSw.Name);
		Check("switch: on without its go-ahead (a hand edit, a save) goes back off", bcSettled && !bcSw.Cfg.BuyCards);
		GamerFarm.Core.Switches.Set(bcSw, GamerFarm.Core.Switches.Buy, true);
		Check("switch: turned on through it, the switch and its go-ahead together", bcSw.Cfg.BuyCards && GamerFarm.Modules.BuyLedger.Of(bcSw.Name).Ok && GamerFarm.Modules.CardBuyer.On(bcSw));
		bcSw.Cfg.BuyCards = false;
		GamerFarm.Core.Switches.Settle(bcSw.Cfg, bcSw.Name);
		Check("switch: off clears the go-ahead", !GamerFarm.Modules.BuyLedger.Of(bcSw.Name).Ok);
		Check("switch: the pop-up's word for it", (GamerFarm.Core.Switches.FeatureOfWord("buy") == "BuyCards") && (GamerFarm.Core.Switches.FeatureOf("BuyCards") == "BuyCards"));
		string bcApp = BcSrc("src/GamerFarm/wwwroot/app.js");
		Check("switch: the dashboard asks first, with what it would buy and the limits",
			System.Text.RegularExpressions.Regex.IsMatch(bcApp, @"  BuyCards: \{\n    word: 'buy',\n    title: \(\) => t\('Turn on buying cards\?'\),\n.*\n    html: \(d\) => buyPreviewHtml\(d\),")
			&& bcApp.Contains("function buyPreviewHtml(d)", StringComparison.Ordinal));
		var bcNums = GamerFarm.Core.SwitchPreview.Buy(bcP, new GamerFarm.Config.BotConfig { CraftBadges = true, LegitMode = true }, true, "");
		Check("pop-up: the numbers - each set, its cards and price, XP for the money, the limits in the wallet's currency",
			(bcNums.Kind == "buy") && (bcNums.Cards == 4) && (bcNums.Sets.Count == 2) && (bcNums.Sets[0].Names.Single() == "Card 5") && (bcNums.Cost == "0.21 CAD")
			&& (bcNums.DayLimit == "1.50 CAD") && (bcNums.WeekLimit == "8.00 CAD") && bcNums.OwnDayOnly && !bcNums.CraftOff, $"{bcNums.Cost} {bcNums.DayLimit}");

		// ── the commands ──
		Check("command: 'buy' reads its words in any order, one account by name to turn it on, off or buy now",
			(Commands.ParseBuy(["preview"]) == (Commands.BuyAsk.Preview, null)) && (Commands.ParseBuy(["new", "preview"]) == (Commands.BuyAsk.Preview, "new"))
			&& (Commands.ParseBuy(["on", "new"]) == (Commands.BuyAsk.On, "new")) && (Commands.ParseBuy(["new", "do"]) == (Commands.BuyAsk.Do, "new"))
			&& (Commands.ParseBuy(["on", "all"]).Ask == Commands.BuyAsk.Bad) && (Commands.ParseBuy(["do"]).Ask == Commands.BuyAsk.Bad) && (Commands.ParseBuy([]) == (Commands.BuyAsk.List, null)));
		var bcMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bcManaged = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(bcMgr)!;
		var bcKylro = new GamerFarm.Core.Bot("bc-kylro", new GamerFarm.Config.BotConfig());
		bcManaged["bc-kylro"] = bcKylro;
		string bcOnAll = await Commands.RunAsync(bcMgr, "buy on all");
		string bcOnReply = await Commands.RunAsync(bcMgr, "buy on bc-kylro");
		Check("command: 'buy on <account>' turns it on for that one account and says its limits; never 'all'",
			bcOnAll.StartsWith("buy ", StringComparison.Ordinal) && GamerFarm.Modules.CardBuyer.On(bcKylro) && bcOnReply.Contains("1.50", StringComparison.Ordinal) && bcOnReply.Contains("8.00", StringComparison.Ordinal), bcOnAll + " / " + bcOnReply);
		string bcOffReply = await Commands.RunAsync(bcMgr, "buy off bc-kylro");
		Check("command: 'buy off <account>' turns it off", !GamerFarm.Modules.CardBuyer.On(bcKylro) && bcOffReply.Contains("off", StringComparison.Ordinal));
		string bcSetOn = await Commands.RunAsync(bcMgr, "set bc-kylro BuyCards on");
		Check("command: 'set <account> BuyCards on' shows the preview and how to confirm, and doesn't turn it on",
			!GamerFarm.Modules.CardBuyer.On(bcKylro) && bcSetOn.Contains("To turn it on, type: buy on bc-kylro", StringComparison.Ordinal), bcSetOn);
		Check("Steam chat: 'buy' answers for the account being talked to; turning it on or buying now is the owner's word, a preview is fine",
			Commands.DefaultsToThisBot("buy") && Commands.SteamChatRefusesAnswer(bcMgr, "buy on") && Commands.SteamChatRefusesAnswer(bcMgr, "buy bc-kylro do")
			&& !Commands.SteamChatRefusesAnswer(bcMgr, "buy preview") && !Commands.SteamChatRefusesAnswer(bcMgr, "buy off")
			&& (Commands.ThisBotFilledIn(bcMgr, "buy preview", "bc-kylro") == "buy bc-kylro preview"));
		await bcKylro.DisposeAsync();

		// ── backups and account files ──
		Check("backup: the money spent buying cards is one of the account's files", GamerFarm.Config.ConfigStore.AccountFiles.Contains(("state", "buy-", ".json")));
		var bcKeep = typeof(GamerFarm.Core.Backup).GetMethod("KeepOwnApprovals", BindingFlags.NonPublic | BindingFlags.Static)!;
		string bcHere = Path.Combine(bcRoot, "config", "state", "buy-restored.json");
		File.WriteAllText(bcHere, "{\"Ok\":false,\"Entries\":[]}");
		byte[] bcCame = System.Text.Encoding.UTF8.GetBytes("{\"Ok\":true,\"Entries\":[{\"At\":\"2026-10-13T10:00:00Z\",\"Cents\":120,\"Currency\":20,\"App\":5,\"Card\":\"5-a\",\"Pending\":false}]}");
		var bcMerged = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.Nodes.JsonObject>((byte[]) bcKeep.Invoke(null, ["state/buy-restored.json", bcCame, bcHere])!)!;
		Check("backup: a restore never turns buying on - this PC's go-ahead stays - and brings the money spent back",
			(bcMerged["Ok"]!.GetValue<bool>() == false) && (bcMerged["Entries"]!.AsArray().Count == 1));
		Check("backup: the restore re-reads the buying list", BcSrc("src/GamerFarm/Core/Backup.cs").Contains("Modules.BuyLedger.ForgetLoaded();", StringComparison.Ordinal));
	} finally {
		GamerFarm.Log.Suppressed = bcWasSuppressed;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.UseRoot(bcRealRoot);

		TestTemp.Gone(bcRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.2: the wake time while asleep, and the end of a sitting ──
internal static void Block267() {
	string wkRepo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
	string WkSrc(string rel) => File.ReadAllText(Path.Combine(wkRepo, rel)).Replace("\r\n", "\n");
	var wkCfg = new GamerFarm.Config.BotConfig { DayStartTime = 14 * 60, DayStartVaryMinutes = 45 };

	// Asleep after bedtime: yesterday's wake (14:46) is gone and today's isn't rolled yet - the window says when.
	DateTime wkNight = new(2026, 10, 14, 2, 30, 0, DateTimeKind.Local);
	DateTime wkYesterdayWake = new(2026, 10, 13, 14, 46, 0, DateTimeKind.Local);
	Check("wake time: asleep after bedtime shows the next window, not yesterday's wake",
		GamerFarm.Modules.HumanMode.UpText(wkYesterdayWake, wkNight, wkCfg) == "13:15-14:45",
		GamerFarm.Modules.HumanMode.UpText(wkYesterdayWake, wkNight, wkCfg));
	Check("wake time: while today's planned wake is still ahead it's that time",
		GamerFarm.Modules.HumanMode.UpText(wkNight.AddHours(11), wkNight, wkCfg) == "13:30");
	Check("wake time: a window that doesn't vary is one time",
		GamerFarm.Modules.HumanMode.UpText(wkYesterdayWake, wkNight, new GamerFarm.Config.BotConfig { DayStartTime = 14 * 60, DayStartVaryMinutes = 0 }) == "14:00");

	var wkAfterBed = GamerFarm.Modules.HumanMode.UpWindow(wkYesterdayWake, wkNight, wkCfg);
	Check("wake time: after midnight the window is today's",
		wkAfterBed is { } wa && (wa.From == new DateTime(2026, 10, 14, 13, 15, 0)) && (wa.To == new DateTime(2026, 10, 14, 14, 45, 0)), $"{wkAfterBed}");
	DateTime wkEvening = new(2026, 10, 14, 21, 30, 0, DateTimeKind.Local);
	var wkDone = GamerFarm.Modules.HumanMode.UpWindow(new DateTime(2026, 10, 14, 13, 50, 0), wkEvening, wkCfg);
	Check("wake time: done for the day in the evening, the window is tomorrow's",
		wkDone is { } wd && (wd.From == new DateTime(2026, 10, 15, 13, 15, 0)), $"{wkDone}");
	DateTime wkInWindow = new(2026, 10, 14, 13, 20, 0, DateTimeKind.Local);
	var wkOff = GamerFarm.Modules.HumanMode.UpWindow(new DateTime(2026, 10, 14, 13, 16, 0), wkInWindow, wkCfg);
	Check("wake time: a day off rolled this afternoon comes back in tomorrow's window, not today's",
		wkOff is { } wo && (wo.From.Date == new DateTime(2026, 10, 15)), $"{wkOff}");
	Check("wake time: no window while the planned wake is ahead", GamerFarm.Modules.HumanMode.UpWindow(wkNight.AddHours(11), wkNight, wkCfg) == null);

	// finding 8: just past the planned wake, still before bedtime and under three hours, the chip's window is null so it
	// reads "any moment" - never jumping to tomorrow's window.
	DateTime wkJustWoke = new(2026, 10, 14, 13, 32, 0, DateTimeKind.Local);   // 2 min past a 13:30 wake
	DateTime wkPlanned = new(2026, 10, 14, 13, 30, 0, DateTimeKind.Local);
	DateTime wkBed = new(2026, 10, 15, 1, 0, 0, DateTimeKind.Local);
	Check("wake time: the chip window is empty just past the wake (any moment), not tomorrow's",
		GamerFarm.Modules.HumanMode.WindowWhenWaking(wkPlanned, wkBed, wkJustWoke, wkCfg) == null);
	Check("wake time: once more than three hours past the wake the window returns",
		GamerFarm.Modules.HumanMode.WindowWhenWaking(wkPlanned, wkBed, wkPlanned.AddHours(4), wkCfg) is { });
	Check("wake time: past bedtime the window returns even within three hours",
		GamerFarm.Modules.HumanMode.WindowWhenWaking(wkPlanned, wkPlanned.AddMinutes(10), wkPlanned.AddMinutes(20), wkCfg) is { });

	// finding 11: a day off says "back tomorrow" as tomorrow's wake, not today's - its window until the time is picked.
	Check("wake time: a day off's back-tomorrow, before tomorrow's wake is picked, is tomorrow's window",
		GamerFarm.Modules.HumanMode.NextUpText(null, new DateTime(2026, 10, 14), new DateTime(2026, 10, 14, 13, 20, 0), wkCfg) == "13:15-14:45",
		GamerFarm.Modules.HumanMode.NextUpText(null, new DateTime(2026, 10, 14), new DateTime(2026, 10, 14, 13, 20, 0), wkCfg));
	Check("wake time: the day-off log line picks tomorrow's wake and says it",
		WkSrc("src/GamerFarm/Modules/HumanMode.cs").Contains("PickNextWake();\n\t\t\tLog.Info(new Said(\"taking today off - back tomorrow around {0}\", UpAt())", StringComparison.Ordinal));

	// finding 7 + 10: the Sitting column / chip past bedtime shows the window or any-moment, never a wrong-day countdown.
	Check("wake time: the Sitting column shows the window when asleep, else is left empty",
		WkSrc("src/GamerFarm/Core/BotStatus.cs").Contains("sitting = human.UpWindowNow is { } w ? new Said(\"up {0}\"", StringComparison.Ordinal));
	Check("wake time: the dashboard chip says any moment when the wake time is in the past",
		WkSrc("src/GamerFarm/wwwroot/app.js").Contains("new Date(b.Until).getTime() <= Date.now()) return `${b.Status} · ${t('any moment')}`", StringComparison.Ordinal));

	DateTime wkNowUtc = DateTime.UtcNow;
	DateTime wkFrom = DateTime.Now.Date.AddDays(1).AddHours(13).AddMinutes(15), wkTo = wkFrom.AddMinutes(90);
	Check("wake time: the chip and mini mode say the window",
		GamerFarm.Core.StateTime.When("asleep", wkNowUtc.AddHours(5), wkNowUtc, (wkFrom, wkTo)).ToEnglish() == "up 13:15-14:45",
		GamerFarm.Core.StateTime.When("asleep", wkNowUtc.AddHours(5), wkNowUtc, (wkFrom, wkTo)).ToEnglish());
	Check("wake time: just past its wake it still says any moment",
		GamerFarm.Core.StateTime.When("asleep", wkNowUtc.AddMinutes(-2), wkNowUtc, (wkFrom, wkTo)).ToEnglish() == "any moment");

	string wkHuman = WkSrc("src/GamerFarm/Modules/HumanMode.cs");
	string wkApp = WkSrc("src/GamerFarm/wwwroot/app.js");
	Check("wake time: every \"up\" and \"back\" the account says goes through the window rule",
		!wkHuman.Contains("(NextWakeTime()).ToString(\"HH:mm\")", StringComparison.Ordinal) && wkHuman.Contains("UpAt()", StringComparison.Ordinal)
		&& WkSrc("src/GamerFarm/Core/BotStatus.cs").Contains("UpWindowNow", StringComparison.Ordinal)
		&& WkSrc("src/GamerFarm/Web/WebHost.cs").Contains("UpFrom = ", StringComparison.Ordinal)
		&& wkApp.Contains("b.UpFrom && b.UpTo", StringComparison.Ordinal));

	// The end of a sitting
	Check("end of a sitting: a sitting with under 2 minutes left isn't carried on after a restart",
		!GamerFarm.Modules.HumanMode.CarriesOn(TimeSpan.FromSeconds(40)) && !GamerFarm.Modules.HumanMode.CarriesOn(TimeSpan.FromSeconds(110))
		&& GamerFarm.Modules.HumanMode.CarriesOn(TimeSpan.FromMinutes(3)));
	DateTime wkU = new(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc);
	Check("end of a sitting: time left never reads 0m",
		(GamerFarm.Modules.HumanMode.LeftWords(wkU.AddSeconds(20), wkU) == "1m") && (GamerFarm.Modules.HumanMode.LeftWords(wkU.AddSeconds(-5), wkU) == "1m")
		&& (GamerFarm.Modules.HumanMode.LeftWords(wkU.AddMinutes(90), wkU) == "1h30m"),
		GamerFarm.Modules.HumanMode.LeftWords(wkU.AddSeconds(20), wkU));
	Check("end of a sitting: the cut-off sitting that's over ends the way a sitting does - a break or switching",
		wkHuman.Contains("if (!CarriesOn(was.Ends - now))", StringComparison.Ordinal)
		&& WkSrc("src/GamerFarm/Core/BotStatus.cs").Contains("Math.Max(1, total - done)", StringComparison.Ordinal));
	// nit: an already-ended sitting (Ends <= now) must reach that same end-of-sitting path, not snap into a fresh game.
	Check("end of a sitting: an over sitting no longer short-circuits to a brand-new game",
		!wkHuman.Contains("(was.Ends <= now) || !MayCarryOn(was)", StringComparison.Ordinal)
		&& wkHuman.Contains("if (!MayCarryOn(was)) {", StringComparison.Ordinal));
}
}
