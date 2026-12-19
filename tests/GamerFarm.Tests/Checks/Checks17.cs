using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── 1.8.1: booster packs and levelling ──
// Automatic "Make booster packs": the closest normal badge first, never a maxed badge or a foil, the gems kept, one pack a
// game a day, a human-mode account only in its day; its own packs found and opened; the setting's carry-over and section.
internal static async Task Block244Async() {
	Check("levelling: a pack's price gives its set's size (6000 / cards)",
		(GamerFarm.Modules.BoosterPick.SetSize(1200) == 5) && (GamerFarm.Modules.BoosterPick.SetSize(857) == 7) && (GamerFarm.Modules.BoosterPick.SetSize(667) == 9)
		&& (GamerFarm.Modules.BoosterPick.SetSize(462) == 13) && (GamerFarm.Modules.BoosterPick.SetSize(400) == 15) && (GamerFarm.Modules.BoosterPick.SetSize(0) == 0));

	GamerFarm.Modules.Boosters.Offer BOffer(uint app, uint price, bool unavailable = false) => new(app, "Game" + app, 1, price, unavailable, "");
	var bOffers = new Dictionary<uint, GamerFarm.Modules.Boosters.Offer>();
	foreach (var o in new[] { BOffer(10, 667), BOffer(20, 1200), BOffer(30, 400), BOffer(40, 1200), BOffer(50, 667, unavailable: true), BOffer(60, 1200), BOffer(70, 1200), BOffer(80, 1200), BOffer(90, 1200) }) bOffers[o.AppId] = o;
	var bpage = new GamerFarm.Modules.Boosters.Page(5000, 5000, 0, bOffers);

	// Badges as Steam's GetBadges says them: 30 maxed, 40 has only a foil badge (border 1), 80 at level 3, 90 a foil and level 1.
	var bbadges = GamerFarm.Core.SpareBadges.Parse("""
		{"response":{"player_xp":1000,"player_level":10,"badges":[
		 {"appid":30,"level":5,"border_color":0},{"appid":40,"level":1,"border_color":1},{"appid":80,"level":3,"border_color":0},
		 {"appid":90,"level":1,"border_color":1},{"appid":90,"level":1,"border_color":0}]}}
		""")!;

	// The inventory: 10 holds 7 of its 9 cards, 20 two of 5, 40 all 5 as FOILS only, 80 two full sets, 90 four of 5.
	var binv = new GamerFarm.Core.InventoryContents { Complete = true };
	ulong nextAsset = 100;
	void BCard(uint app, string card, bool foil = false, int copies = 1) {
		for (int i = 0; i < copies; i++) {
			string cls = $"{app}-{card}-{foil}";
			binv.Assets.Add(System.Text.Json.JsonDocument.Parse($"{{\"assetid\":\"{nextAsset++}\",\"classid\":\"{cls}\",\"instanceid\":\"0\",\"amount\":\"1\"}}").RootElement);
			binv.Descriptions[cls + "_0"] = System.Text.Json.JsonDocument.Parse($"{{\"type\":\"Game{app} {(foil ? "Foil " : "")}Trading Card\",\"market_hash_name\":\"{app}-{card}{(foil ? " (Foil)" : "")}\",\"market_fee_app\":\"{app}\"}}").RootElement;
		}
	}
	for (int c = 0; c < 7; c++) BCard(10, "c" + c);
	BCard(10, "c0", copies: 2);   // spare copies don't count twice
	BCard(20, "a"); BCard(20, "b");
	for (int c = 0; c < 5; c++) BCard(40, "f" + c, foil: true);
	for (int c = 0; c < 5; c++) BCard(80, "s" + c, copies: 2);
	for (int c = 0; c < 4; c++) BCard(90, "n" + c);
	var bcards = GamerFarm.Core.LevelPlanner.NormalCards(binv);
	Check("levelling: foil cards are never counted toward a set", !bcards.ContainsKey(40) && (bcards[10].Count == 7));

	DateTime bnow = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
	var bmade = new Dictionary<uint, DateTime> { [70] = bnow.AddHours(-3) };
	var branking = GamerFarm.Modules.BoosterPick.Rank(bpage, bbadges.Levels, bcards, [60], bmade, bnow);
	string order = string.Join(",", branking.Ranked.Select(static c => $"{c.App}:{c.Missing}"));
	Check("levelling: the closest normal badge comes first - fewest cards missing, counting the cards held",
		order == "90:1,10:2,20:3,40:5", order);
	Check("levelling: a maxed badge, one the cards held already finish, a never-open game and one made today are left out",
		!order.Contains("30:") && !order.Contains("80:") && !order.Contains("60:") && !order.Contains("50:") && !order.Contains("70:")
		&& (branking.Maxed == 1) && (branking.Finished == 1) && (branking.NeverOpen == 1) && (branking.MadeToday == 2),
		$"{branking.Maxed} {branking.Finished} {branking.NeverOpen} {branking.MadeToday}");
	Check("levelling: a foil badge is no level - game 40 with only a foil badge counts as level 0, 90's foil badge isn't its level",
		branking.Ranked.Single(static c => c.App == 40).Level == 0 && branking.Ranked.Single(static c => c.App == 90).Level == 1);

	// One a day: made 23 hours ago it waits, 25 hours ago it's back.
	var day23 = GamerFarm.Modules.BoosterPick.Rank(bpage, bbadges.Levels, bcards, [], new Dictionary<uint, DateTime> { [90] = bnow.AddHours(-23) }, bnow);
	var day25 = GamerFarm.Modules.BoosterPick.Rank(bpage, bbadges.Levels, bcards, [], new Dictionary<uint, DateTime> { [90] = bnow.AddHours(-25) }, bnow);
	Check("levelling: one pack a game a day - made 23 hours ago it waits, 25 hours ago it's picked again",
		(day23.Ranked[0].App == 10) && (day25.Ranked[0].App == 90));

	// 1.9.0: a game with booster packs bought instead of cards still to open is never packed for meanwhile - a pack made
	// here and one bought are never taken for each other.
	var dayBought = GamerFarm.Modules.BoosterPick.Rank(bpage, bbadges.Levels, bcards, [], new Dictionary<uint, DateTime>(), bnow, bought: [90]);
	Check("levelling: a game whose bought booster packs are still to open is left out (and counted)",
		(dayBought.Ranked[0].App == 10) && dayBought.Ranked.All(static c => c.App != 90) && (dayBought.Bought == 1));
	// Gems: the closest only, its price plus the gems kept.
	var gemsShort = GamerFarm.Modules.BoosterPick.Choose(branking, 1299, 100, dayOpen: true);
	var gemsJust = GamerFarm.Modules.BoosterPick.Choose(branking, 1300, 100, dayOpen: true);
	Check("levelling: no pack while the gems don't cover the price plus the gems kept - and no cheaper game further away instead",
		(gemsShort.Next == null) && gemsShort.WaitingForGems && (gemsJust.Next?.App == 90), gemsShort.Why.ToEnglish());
	var asleep = GamerFarm.Modules.BoosterPick.Choose(branking, 5000, 0, dayOpen: false);
	Check("levelling: a human-mode account outside its day makes nothing", (asleep.Next == null) && !asleep.WaitingForGems, asleep.Why.ToEnglish());
	var allMaxed = GamerFarm.Modules.BoosterPick.Choose(GamerFarm.Modules.BoosterPick.Rank(bpage, new Dictionary<uint, int> { [10] = 5, [20] = 5, [30] = 5, [40] = 5, [60] = 5, [70] = 5, [80] = 5, [90] = 5 }, bcards, [], new Dictionary<uint, DateTime>(), bnow), 5000, 0, true);
	Check("levelling: every badge maxed - nothing is made", allMaxed.Next == null, allMaxed.Why.ToEnglish());

	// The numbers: one card missing of 9 at 667 gems is 9 x H(1) / 3 = 3 packs, about 2,000 gems.
	var oneMissing = new GamerFarm.Modules.BoosterPick.Candidate(1, "x", 667, 9, 0, 8, 1, 0);
	var fiveMissing = oneMissing with { Have = 4, Missing = 5 };
	Check("levelling: gems to the next level follow the coupon collector - about 2000 x H(missing), whatever the set's size",
		(GamerFarm.Modules.BoosterPick.ExpectedGems(oneMissing) == 2001) && (GamerFarm.Modules.BoosterPick.ExpectedGems(fiveMissing) == 4569)
		&& Math.Abs(GamerFarm.Modules.BoosterPick.ExpectedPacks(oneMissing) - 3) < 0.001,
		$"{GamerFarm.Modules.BoosterPick.ExpectedGems(oneMissing)} {GamerFarm.Modules.BoosterPick.ExpectedGems(fiveMissing)}");
	string explained = GamerFarm.Modules.BoosterPick.Explain("acct", 2, bpage, branking, 0, true, false, 0);
	Check("levelling: 'booster plan' names the game, its cards and price, the gems per level and that crafting is off",
		explained.Contains("Game90 (90)", StringComparison.Ordinal) && explained.Contains("4 of its 5 cards", StringComparison.Ordinal)
		&& explained.Contains("1,200 gems", StringComparison.Ordinal) && explained.Contains("XP per 1,000 gems", StringComparison.Ordinal)
		&& explained.Contains("'Craft badges from card sets' is off", StringComparison.Ordinal), explained);

	// Its own packs: by the id Steam gave, or the first pack of the game that came in after it was made.
	List<(string App, ulong Asset)> invPacks = [("10", 500), ("10", 700), ("10", 800), ("20", 900)];
	var byId = new GamerFarm.Modules.BoosterPick.OwnPack(10, "Game10", 800, 0, bnow);
	var byAfter = new GamerFarm.Modules.BoosterPick.OwnPack(10, "Game10", 0, 600, bnow);
	var gonePack = new GamerFarm.Modules.BoosterPick.OwnPack(10, "Game10", 1234, 0, bnow);
	Check("levelling: the pack it made is found by its own id, or as the first of its game that came in after",
		(GamerFarm.Modules.BoosterPick.Find(byId, invPacks, []) == 800) && (GamerFarm.Modules.BoosterPick.Find(byAfter, invPacks, []) == 700)
		&& (GamerFarm.Modules.BoosterPick.Find(byAfter, invPacks, [700]) == 800) && (GamerFarm.Modules.BoosterPick.Find(gonePack, invPacks, []) == 0));
	var madeAnswer = GamerFarm.Modules.Boosters.ParseMade("""{"purchase_result":{"communityitemid":"28411","appid":10,"item_type":0,"success":1},"goo_amount":"4333","tradable_goo_amount":"4333","untradable_goo_amount":0}""");
	var refusedMake = GamerFarm.Modules.Boosters.ParseMade("""{"purchase_eresult":15}""");
	Check("levelling: making a pack reads the gems left and the pack's id; a refusal is no pack",
		madeAnswer is { Ok: true, Gems: 4333, ItemId: 28411 } && !refusedMake.Ok);

	// The choice and its carry-over.
	var pickCfg = new GamerFarm.Config.BotConfig { BoosterPackGames = [730] };
	var pickBot = new GamerFarm.Core.Bot("harness-boostmode", pickCfg);
	pickCfg.BoosterMake = 1;
	bool listed = GamerFarm.Modules.Boosters.Games(pickBot).SequenceEqual<uint>([730]);
	pickCfg.BoosterMake = 2;
	bool autoNoList = GamerFarm.Modules.Boosters.Games(pickBot).Count == 0;
	pickCfg.BoosterMake = 0;
	bool offNoList = GamerFarm.Modules.Boosters.Games(pickBot).Count == 0;
	Check("levelling: the game list counts only under \"games I pick\"", listed && autoNoList && offNoList);
	await pickBot.DisposeAsync();

	var settleAuto = new GamerFarm.Config.BotConfig { SpareGems = 0 };
	settleAuto.BoosterMake = 2;
	bool fromAuto = GamerFarm.Modules.BoosterPick.Settle(settleAuto, 0, "harness") && (settleAuto.SpareGems == 1);
	var settleSacks = new GamerFarm.Config.BotConfig { SpareGems = 2 };
	settleSacks.BoosterMake = 2;
	bool fromSacks = GamerFarm.Modules.BoosterPick.Settle(settleSacks, 1, "harness") && (settleSacks.SpareGems == 1);
	var settleSent = new GamerFarm.Config.BotConfig { SpareGems = 3 };
	settleSent.BoosterMake = 2;
	var settleAlready = new GamerFarm.Config.BotConfig { SpareGems = 2 };
	settleAlready.BoosterMake = 2;
	var settlePicked = new GamerFarm.Config.BotConfig { SpareGems = 2 };
	settlePicked.BoosterMake = 1;
	Check("levelling: picking automatic keeps gems loose when they were automatic or sacks - nothing else, and only when it's picked",
		fromAuto && fromSacks && !GamerFarm.Modules.BoosterPick.Settle(settleSent, 0, "harness") && (settleSent.SpareGems == 3)
		&& !GamerFarm.Modules.BoosterPick.Settle(settleAlready, 2, "harness") && (settleAlready.SpareGems == 2)
		&& !GamerFarm.Modules.BoosterPick.Settle(settlePicked, 0, "harness") && (settlePicked.SpareGems == 2));

	string bmRealRoot = GamerFarm.Config.ConfigStore.Root;
	string bmRoot = Path.Combine(Path.GetTempPath(), "nf-boostmake-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(bmRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(bmRoot);

	try {
		string BWrite(string name, string json) { File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, name + ".json"), json); return name; }
		var withList = GamerFarm.Config.ConfigStore.LoadBot(BWrite("bm-list", """{"BoosterPackGames":[730,440]}"""))!;
		var emptyList = GamerFarm.Config.ConfigStore.LoadBot(BWrite("bm-empty", """{"BoosterPackGames":[]}"""))!;
		var chosen = GamerFarm.Config.ConfigStore.LoadBot(BWrite("bm-auto", """{"BoosterMake":2,"BoosterPackGames":[730]}"""))!;
		var oldText = GamerFarm.Config.ConfigStore.LoadBot(BWrite("bm-text", """{"BoosterGames":"730"}"""))!;
		Check("levelling: an old list becomes \"games I pick\" with that list, an empty one off, a choice made stays",
			(withList.BoosterMake == 1) && withList.BoosterPackGames.SequenceEqual<uint>([730, 440]) && (emptyList.BoosterMake == 0)
			&& (chosen.BoosterMake == 2) && (oldText.BoosterMake == 1)
			&& System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "bm-list.json")), @"""BoosterMake"":\s*1"),
			$"{withList.BoosterMake} {emptyList.BoosterMake} {chosen.BoosterMake} {oldText.BoosterMake}");

		var mem = new GamerFarm.Modules.BoosterPick.Memory();
		mem.Made[10] = DateTime.UtcNow;
		mem.Owed.Add(byAfter);
		mem.Save("bm-mem");
		var memBack = GamerFarm.Modules.BoosterPick.Memory.Load("bm-mem");
		Check("levelling: the packs it made and still has to open are kept over a restart",
			(memBack.Owed.Count == 1) && (memBack.Owed[0] == byAfter) && memBack.Made.ContainsKey(10));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(bmRealRoot);

		TestTemp.Gone(bmRoot);   // tried again while a late write lets go (slow Macs)
	}

	// Badge crafting looks sooner once a pack it made is opened - but never cuts Steam's back-off short.
	var lsBot = new GamerFarm.Core.Bot("harness-looksoon", new GamerFarm.Config.BotConfig { CraftBadges = true });
	var lsCraft = new GamerFarm.Modules.BadgeCraft(lsBot);
	FieldInfo lsNext = typeof(GamerFarm.Modules.BadgeCraft).GetField("_nextSweep", BindingFlags.NonPublic | BindingFlags.Instance)!;
	FieldInfo lsBack = typeof(GamerFarm.Modules.BadgeCraft).GetField("_backoffUntil", BindingFlags.NonPublic | BindingFlags.Instance)!;
	lsNext.SetValue(lsCraft, DateTime.UtcNow.AddHours(20));
	lsCraft.LookSoon();
	bool sooner = (DateTime) lsNext.GetValue(lsCraft)! < DateTime.UtcNow.AddMinutes(41);
	lsNext.SetValue(lsCraft, DateTime.UtcNow.AddHours(5));
	lsBack.SetValue(lsCraft, DateTime.UtcNow.AddHours(5));
	lsCraft.LookSoon();
	bool backOffKept = (DateTime) lsNext.GetValue(lsCraft)! > DateTime.UtcNow.AddHours(4);
	Check("levelling: a pack it made opened - badges are looked at within the hour, unless Steam asked crafting to wait", sooner && backOffKept);
	await lsBot.DisposeAsync();

	// Everything about booster packs in one section, in the order it happens.
	string[] packOrder = ["BoosterMake", "BoosterPackGames", "BoosterGems", "BoosterKeepGems", "OpenBoosterPacks", "BoosterUnopened"];
	List<int> packAt = [.. packOrder.Select(n => GamerFarm.Config.Settings.Bot.ToList().FindIndex(d => d.Name == n))];
	Check("levelling: every booster setting is in \"Booster packs\" - making, then opening, then the ones it doesn't open",
		packOrder.All(n => GamerFarm.Config.Settings.FindBot(n)!.Part == "Booster packs") && packAt.SequenceEqual(packAt.Order()) && packAt.All(static i => i >= 0)
		&& !GamerFarm.Config.Settings.Bot.Any(static d => (d.Section == GamerFarm.Config.Settings.SecBadges) && d.Name.StartsWith("Booster", StringComparison.Ordinal))
		&& (GamerFarm.Config.Settings.FindBot("BoosterPackGames")!.ShowWhen == "BoosterMake=1")
		&& (GamerFarm.Config.Settings.FindBot("BoosterUnopened")!.ShowWhen == null)
		&& (GamerFarm.Config.Settings.BotDefaults.BoosterMake == 0), string.Join(",", packAt));
	// The packs automatic made and hasn't opened: let go of once it isn't automatic, once two days old, once their game is
	// never to be opened - then "Open booster packs" and "Packs it doesn't open" decide them like any other.
	DateTime relNow = DateTime.UtcNow;
	GamerFarm.Modules.BoosterPick.Memory RelMem() {
		var m = new GamerFarm.Modules.BoosterPick.Memory();
		m.Add(new GamerFarm.Modules.BoosterPick.OwnPack(10, "Game10", 800, 0, relNow.AddHours(-1)));
		m.Add(new GamerFarm.Modules.BoosterPick.OwnPack(20, "Game20", 0, 600, relNow.AddHours(-1)));
		m.Add(new GamerFarm.Modules.BoosterPick.OwnPack(30, "Game30", 900, 0, relNow.AddDays(-3)));
		return m;
	}
	var relPick = RelMem();
	var letPick = relPick.Release(GamerFarm.Modules.BoosterPick.Pick, [], relNow);
	var relOff = RelMem();
	var letOff = relOff.Release(GamerFarm.Modules.BoosterPick.Off, [], relNow);
	Check("levelling: once \"Make booster packs\" isn't automatic, the packs it made and hadn't opened are let go of - none hidden any more",
		(letPick.Count == 3) && letPick.All(static l => l.Why == GamerFarm.Modules.BoosterPick.Let.NotAutomatic) && (relPick.CountOwed() == 0) && (relPick.Ids().Count == 0)
		&& (letOff.Count == 3) && (relOff.Ids().Count == 0), $"{letPick.Count} {letOff.Count}");
	var relAuto = RelMem();
	var letAuto = relAuto.Release(GamerFarm.Modules.BoosterPick.Auto, [], relNow);
	Check("levelling: a pack it made over 2 days ago is let go of whatever the choice - the fresh ones stay its own",
		(letAuto.Count == 1) && (letAuto[0].Pack.App == 30) && (letAuto[0].Why == GamerFarm.Modules.BoosterPick.Let.TooOld)
		&& relAuto.Ids().SetEquals([800]) && (relAuto.CountOwed() == 2), string.Join(" ", letAuto));
	var relNever = RelMem();
	var letNever = relNever.Release(GamerFarm.Modules.BoosterPick.Auto, [10], relNow);
	Check("levelling: a pack whose game went on \"Never open\" after it was made isn't opened - it's let go of, and stays shut",
		letNever.Any(static l => (l.Pack.App == 10) && (l.Why == GamerFarm.Modules.BoosterPick.Let.NeverOpen)) && !relNever.Ids().Contains(800));

	// The same through what a spare-items look asks, from the file kept over a restart - and said in the log once.
	string relRealRoot = GamerFarm.Config.ConfigStore.Root;
	string relRoot = Path.Combine(Path.GetTempPath(), "nf-boostrel-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(relRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(relRoot);

	try {
		var relCfg = new GamerFarm.Config.BotConfig();
		relCfg.BoosterMake = GamerFarm.Modules.BoosterPick.Auto;
		var relBot = new GamerFarm.Core.Bot("harness-boostrel", relCfg);
		RelMem().Save(relBot.Name);
		HashSet<ulong> whileAuto = GamerFarm.Modules.BoosterPick.OwnPackIds(relBot);
		relCfg.BoosterNeverOpen = [10];
		HashSet<ulong> afterNever = GamerFarm.Modules.BoosterPick.OwnPackIds(relBot);
		RelMem().Save(relBot.Name);
		relCfg.BoosterNeverOpen = [];
		relCfg.BoosterMake = GamerFarm.Modules.BoosterPick.Pick;
		long relSeq = GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		HashSet<ulong> afterPick = GamerFarm.Modules.BoosterPick.OwnPackIds(relBot);
		HashSet<ulong> again = GamerFarm.Modules.BoosterPick.OwnPackIds(relBot);
		int said = GamerFarm.Log.Since(relSeq).Count(static e => e.Said.ToEnglish().Contains("isn't automatic any more", StringComparison.Ordinal));
		Check("levelling: a spare-items look sees the packs as its own only while it's automatic - after that none, saved, and said once",
			whileAuto.SetEquals([800]) && (afterNever.Count == 0) && (afterPick.Count == 0) && (again.Count == 0) && (said == 1)
			&& (GamerFarm.Modules.BoosterPick.Memory.Load(relBot.Name).CountOwed() == 0), $"{string.Join(",", whileAuto)} | {said}");
		await relBot.DisposeAsync();
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(relRealRoot);

		TestTemp.Gone(relRoot);   // tried again while a late write lets go (slow Macs)
	}

	// A pack recorded without its id gets it as soon as the inventory shows it - kept out of "Packs it doesn't open" from then.
	var locMem = new GamerFarm.Modules.BoosterPick.Memory();
	locMem.Add(new GamerFarm.Modules.BoosterPick.OwnPack(10, "Game10", 0, 600, relNow.AddMinutes(-5)));
	locMem.Add(new GamerFarm.Modules.BoosterPick.OwnPack(10, "Game10", 0, 600, relNow.AddMinutes(-4)));
	bool locNone = !locMem.Locate([("10", 500)]) && (locMem.Ids().Count == 0);
	bool locFound = locMem.Locate([("10", 500), ("10", 700), ("10", 800), ("20", 900)]);
	Check("levelling: a pack it made without an id gets one once the inventory shows it - each its own pack, saved with it",
		locNone && locFound && locMem.Ids().SetEquals([700, 800]) && !locMem.Locate([("10", 700), ("10", 800)]), string.Join(",", locMem.Ids()));

	// Steam not answering isn't "no pack": noted as maybe made, adopted when a new pack of the game shows up, let go of when
	// the booster creator page shows the game wasn't made after all.
	GamerFarm.Modules.BoosterPick.Memory MaybeMem() {
		var m = new GamerFarm.Modules.BoosterPick.Memory();
		m.NoteMade(10, relNow);
		m.Add(new GamerFarm.Modules.BoosterPick.OwnPack(10, "Game10", 0, 600, relNow, Maybe: true, SetSize: 9));
		return m;
	}
	var stillOpen = new GamerFarm.Modules.Boosters.Page(5000, 5000, 0, new Dictionary<uint, GamerFarm.Modules.Boosters.Offer> { [10] = BOffer(10, 667) });
	var madeToday = new GamerFarm.Modules.Boosters.Page(5000, 5000, 0, new Dictionary<uint, GamerFarm.Modules.Boosters.Offer> { [10] = BOffer(10, 667, unavailable: true) });
	var maybeGone = MaybeMem();
	bool goneWhenOpen = (maybeGone.NotMade(stillOpen).Count == 1) && (maybeGone.CountOwed() == 0) && !maybeGone.Made.ContainsKey(10);
	var maybeKept = MaybeMem();
	bool keptWhenMade = (maybeKept.NotMade(madeToday).Count == 0) && (maybeKept.CountOwed() == 1) && maybeKept.Made.ContainsKey(10);
	var maybeFound = MaybeMem();
	bool adopted = maybeFound.Locate([("10", 500), ("10", 701)]) && maybeFound.Ids().SetEquals([701]) && !maybeFound.Snapshot()[0].Maybe
		&& (maybeFound.NotMade(stillOpen).Count == 0);
	Check("levelling: no answer to making a pack is \"maybe made\" - a new pack of the game is adopted, the page showing the game still open lets it go",
		goneWhenOpen && keptWhenMade && adopted, $"{goneWhenOpen} {keptWhenMade} {adopted}");
	var notSentBot = new GamerFarm.Core.Bot("harness-boostnosend", new GamerFarm.Config.BotConfig());
	var notSent = await GamerFarm.Modules.Boosters.MakeAsync(notSentBot, BOffer(10, 667), 5000, 0);
	Check("levelling: a request that never left this PC (no session) is no pack - not a maybe", !notSent.Ok && !notSent.NoAnswer);
	await notSentBot.DisposeAsync();

	// The list of packs it made is read by a spare-items look while the booster thread changes it.
	var raceCfg = new GamerFarm.Config.BotConfig();
	raceCfg.BoosterMake = GamerFarm.Modules.BoosterPick.Auto;
	var raceBot = new GamerFarm.Core.Bot("harness-boostrace", raceCfg);
	var raceMod = new GamerFarm.Modules.Boosters(raceBot);
	raceBot.AddModule(raceMod);
	var raceMem = (GamerFarm.Modules.BoosterPick.Memory) typeof(GamerFarm.Modules.Boosters).GetProperty("AutoMemory", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(raceMod)!;
	using (var raceStop = new CancellationTokenSource(TimeSpan.FromMilliseconds(400))) {
		Task changer = Task.Run(() => {
			ulong id = 1;
			while (!raceStop.IsCancellationRequested) {
				var p = new GamerFarm.Modules.BoosterPick.OwnPack(10, "Game10", id++, 0, DateTime.UtcNow);
				raceMem.Add(p);
				raceMem.Remove(p);
			}
		});
		string? raceError = null;
		while (!raceStop.IsCancellationRequested) {
			try {
				GamerFarm.Modules.BoosterPick.OwnPackIds(raceBot);
				raceMem.Snapshot();
			} catch (InvalidOperationException e) {
				raceError = e.Message;
				break;
			}
		}
		await changer;
		Check("levelling: the packs it made are read safely while the booster thread adds and opens them", raceError == null, raceError ?? "");
	}
	await raceBot.DisposeAsync();

	// "Games I pick" makes packs only in a human-mode account's own day, as automatic does - not at any hour.
	var pgBot = new GamerFarm.Core.Bot("harness-pickgate", new GamerFarm.Config.BotConfig { LegitMode = true, QuietDelayMinMinutes = 0, QuietDelayMaxMinutes = 0 });
	typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(pgBot, GamerFarm.Core.BotState.Online);
	typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(pgBot, DateTime.UtcNow.AddHours(-2));
	var pgHuman = new GamerFarm.Modules.HumanMode(pgBot);
	pgBot.AddModule(pgHuman);
	void PgSet(string name, object value) => typeof(GamerFarm.Modules.HumanMode).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(pgHuman, value);
	PgSet("_ticked", true);
	PgSet("_warmedUp", true);
	PgSet("_phase", GamerFarm.Modules.HumanMode.Phase.Asleep);
	bool quietWouldGo = GamerFarm.Modules.HumanGate.Quiet(pgBot).Open;
	var pickGate = GamerFarm.Modules.Boosters.PickGate(pgBot);
	bool pickWaits = !pickGate.Open && !pickGate.Waiting().IsEmpty;
	var pgRobot = new GamerFarm.Core.Bot("harness-pickgate-robot", new GamerFarm.Config.BotConfig());
	Check("levelling: \"games I pick\" on a human-mode account waits for its day while it sleeps (any hour was allowed); a robot goes any time",
		quietWouldGo && pickWaits && GamerFarm.Modules.Boosters.PickGate(pgRobot).Open, pickGate.Waiting().ToEnglish());
	await pgBot.DisposeAsync();
	await pgRobot.DisposeAsync();

	// Badge crafting pulled forward by opened packs: at most once every 2 hours on a robot; a human-mode account keeps its
	// planned wait unless a set is actually complete.
	var pullBot = new GamerFarm.Core.Bot("harness-pull", new GamerFarm.Config.BotConfig { CraftBadges = true });
	var pullCraft = new GamerFarm.Modules.BadgeCraft(pullBot);
	FieldInfo pullNext = typeof(GamerFarm.Modules.BadgeCraft).GetField("_nextSweep", BindingFlags.NonPublic | BindingFlags.Instance)!;
	pullNext.SetValue(pullCraft, DateTime.UtcNow.AddHours(20));
	pullCraft.LookSoon();
	DateTime firstPull = (DateTime) pullNext.GetValue(pullCraft)!;
	pullNext.SetValue(pullCraft, DateTime.UtcNow.AddHours(20));   // that look happened; the day's round is set again
	pullCraft.LookSoon();
	pullCraft.LookSoon();
	DateTime secondPull = (DateTime) pullNext.GetValue(pullCraft)!;
	Check("levelling: a robot opening pack after pack pulls the badge look forward at most once every 2 hours",
		(firstPull < DateTime.UtcNow.AddMinutes(41)) && (secondPull >= firstPull + TimeSpan.FromHours(2)) && (secondPull < DateTime.UtcNow.AddHours(3)),
		$"{firstPull:HH:mm} {secondPull:HH:mm}");
	await pullBot.DisposeAsync();

	var humanPullBot = new GamerFarm.Core.Bot("harness-pull-human", new GamerFarm.Config.BotConfig { CraftBadges = true, LegitMode = true });
	var humanCraft = new GamerFarm.Modules.BadgeCraft(humanPullBot);
	DateTime planned = DateTime.UtcNow.AddHours(4);
	pullNext.SetValue(humanCraft, planned);
	humanCraft.LookSoon();
	bool keptPlan = (DateTime) pullNext.GetValue(humanCraft)! == planned;
	humanCraft.LookSoon(setComplete: true);
	bool completeSooner = (DateTime) pullNext.GetValue(humanCraft)! < DateTime.UtcNow.AddMinutes(41);
	Check("levelling: a human-mode account keeps its planned badge look after a pack - unless a whole set is now held, then it crafts at its next chance",
		keptPlan && completeSooner);
	await humanPullBot.DisposeAsync();

	var withoutFull = bcards.Where(static k => k.Key != 80).ToDictionary(static k => k.Key, static k => k.Value);
	Check("levelling: a whole normal set held is seen (80 holds two); 4 of 5, foils only or a maxed badge isn't",
		GamerFarm.Modules.BoosterPick.AnyComplete(bpage, bbadges.Levels, bcards) && !GamerFarm.Modules.BoosterPick.AnyComplete(bpage, bbadges.Levels, withoutFull)
		&& !GamerFarm.Modules.BoosterPick.AnyComplete(bpage, new Dictionary<uint, int> { [80] = 5 }, bcards.Where(static k => k.Key == 80).ToDictionary(static k => k.Key, static k => k.Value)));

	// Foil badges apart from normal ones: normal sets first, a foil refusal backs off foils only, and foils can be left out.
	Type fcT = typeof(GamerFarm.Modules.BadgeCraft);
	Type fcCraftT = fcT.GetNestedType("Craftable", BindingFlags.NonPublic)!;
	object FcSet(uint app, int border) => Activator.CreateInstance(fcCraftT, [app, 1, border, 1])!;
	var fcReady = (IList) Activator.CreateInstance(typeof(List<>).MakeGenericType(fcCraftT))!;
	fcReady.Add(FcSet(730, 1));
	fcReady.Add(FcSet(440, 0));
	MethodInfo fcToCraft = fcT.GetMethod("ToCraft", BindingFlags.NonPublic | BindingFlags.Static)!;
	string FcOrder(bool foils) => string.Join(",", ((IEnumerable) fcToCraft.Invoke(null, [fcReady, foils])!).Cast<object>()
		.Select(c => $"{fcCraftT.GetProperty("AppId")!.GetValue(c)}{((int) fcCraftT.GetProperty("Border")!.GetValue(c)! > 0 ? "f" : "")}"));
	Check("craft: normal sets are crafted before foils, and with foils off only normal ones", (FcOrder(true) == "440,730f") && (FcOrder(false) == "440"), $"{FcOrder(true)} | {FcOrder(false)}");
	var fcBot = new GamerFarm.Core.Bot("harness-foilback", new GamerFarm.Config.BotConfig { CraftBadges = true });
	var fcCraft = new GamerFarm.Modules.BadgeCraft(fcBot);
	MethodInfo fcRefused = fcT.GetMethod("Refused", BindingFlags.NonPublic | BindingFlags.Instance)!;
	bool foilStops = (bool) fcRefused.Invoke(fcCraft, [FcSet(730, 1), DateTime.UtcNow])!;
	DateTime foilWait = (DateTime) fcT.GetField("_foilBackoffUntil", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fcCraft)!;
	DateTime normalWait = (DateTime) fcT.GetField("_backoffUntil", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fcCraft)!;
	bool normalStops = (bool) fcRefused.Invoke(fcCraft, [FcSet(440, 0), DateTime.UtcNow])!;
	Check("craft: a foil badge refused backs off foils only - normal crafting carries on; a normal one refused stops the sweep",
		!foilStops && (foilWait > DateTime.UtcNow.AddHours(4)) && (normalWait == DateTime.MinValue) && normalStops);
	await fcBot.DisposeAsync();
	var foilSetting = GamerFarm.Config.Settings.FindBot("CraftFoilBadges");
	Check("craft: \"Also craft foil badges\" is a per-account switch next to badge crafting, on by default (as before) - an older file keeps foils on",
		(foilSetting != null) && (foilSetting.Section == GamerFarm.Config.Settings.SecBadges) && (foilSetting.ShowWhen == "CraftBadges=true")
		&& GamerFarm.Config.Settings.BotDefaults.CraftFoilBadges && System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{}")!.CraftFoilBadges);
}

// ── 1.8.1: spare items and selling ──
internal static async Task Block245Async() {
	string srRealRoot = GamerFarm.Config.ConfigStore.Root;
	string srRoot = Path.Combine(Path.GetTempPath(), "nf-spare181-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(srRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(srRoot);
	bool srWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	var srHeard = new List<string>();
	Action<GamerFarm.Topic, string, string> srOnHeard = (_, _, text) => { lock (srHeard) { srHeard.Add(text); } };
	GamerFarm.Log.Published += srOnHeard;

	try {
		string srRepo = AppContext.BaseDirectory;
		while (!Directory.Exists(Path.Combine(srRepo, "src", "GamerFarm")) && (Path.GetDirectoryName(srRepo.TrimEnd(Path.DirectorySeparatorChar)) is { } srUp)) {
			srRepo = srUp;
		}

		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		DateTime srNow = new(DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc);
		const uint SG = 999970;   // a made-up game
		const int SrCad = 20;

		GamerFarm.Core.SpareItem SrCard(ulong id, string name = "Ninja", bool foil = false, uint game = SG) =>
			new(id, game, foil ? GamerFarm.Core.SpareKind.FoilCard : GamerFarm.Core.SpareKind.Card, $"{game}-{name}{(foil ? " (Foil)" : "")}", name, true, true, 1, 2, foil ? 1 : 0);

		GamerFarm.Core.SparePlan SrPlan(List<GamerFarm.Core.SpareItem> items, GamerFarm.Core.SpareRules rules, int lowest = 20, int median = 20, int? gems = 40, int? sack = 300,
			Func<GamerFarm.Core.SpareItem, GamerFarm.Core.Said?>? declined = null, Func<GamerFarm.Core.SpareItem, GamerFarm.Core.SpareListings.Step?>? cap = null, Dictionary<uint, int>? levels = null) =>
			GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
				Items = items,
				Badges = new GamerFarm.Core.SpareBadges(levels ?? new Dictionary<uint, int> { [SG] = 5 }, new Dictionary<uint, int> { [SG] = 1 }),
				Rules = rules,
				Received = _ => srNow.AddDays(-60),
				Price = _ => new GamerFarm.Core.MarketPrice(lowest, srNow.AddMinutes(-1), median, 20),
				Currency = SrCad,
				Sack = sack is int s ? new GamerFarm.Core.MarketPrice(s, srNow.AddMinutes(-1), s, 500) : null,
				GemValue = _ => gems,
				Now = srNow,
				Declined = declined ?? (_ => null),
				StepOf = cap ?? (_ => null)
			});

		// ── the first look: what's already there counts as old
		var firstLook = GamerFarm.Core.SpareLedger.Load("sr-first");
		firstLook.Observe([1, 2, 3], srNow);
		Check("first look: every item already in the inventory counts as old, not as just received",
			firstLook.FirstLookDone && new ulong[] { 1, 2, 3 }.All(id => firstLook.Received(id) is DateTime at && (srNow - at > TimeSpan.FromDays(365))));
		firstLook.Observe([1, 2, 3, 4], srNow.AddDays(1));
		Check("first look: an item that comes in after it waits its days", firstLook.Received(4) == srNow.AddDays(1) && (firstLook.Received(1) < srNow.AddYears(-10)));
		var firstPlan = GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
			Items = [SrCard(1), SrCard(2), SrCard(3), SrCard(4)], Badges = new GamerFarm.Core.SpareBadges(new Dictionary<uint, int> { [SG] = 5 }, []),
			Rules = new GamerFarm.Core.SpareRules { On = true }, Received = firstLook.Received, Price = _ => new GamerFarm.Core.MarketPrice(10, srNow.AddDays(1), 10, 20),
			Sack = new GamerFarm.Core.MarketPrice(300, srNow.AddDays(1)), GemValue = _ => 40, Now = srNow.AddDays(1).AddMinutes(1)
		});
		Check("first look: the old ones are spare straight away, the new one is left alone for 7 days",
			(firstPlan.Actions.Count == 3) && (firstPlan.Decisions.Single(static d => d.Item.AssetId == 4).Verdict == GamerFarm.Core.SpareVerdict.Protected),
			string.Join(",", firstPlan.Decisions.Select(static d => $"{d.Item.AssetId}:{d.Verdict}")));
		// A ledger saved by 1.8.0: items seen two days ago, no first-look mark - the next look counts them as old too.
		Directory.CreateDirectory(Path.Combine(srRoot, "config", "state"));
		File.WriteAllText(Path.Combine(srRoot, "config", "state", "spare-sr-upgrade.json"),
			$"{{\"Seen\":{{\"7\":{new DateTimeOffset(srNow.AddDays(-2)).ToUnixTimeSeconds()}}},\"Approved\":true,\"PreviewPosted\":true,\"Day\":\"\",\"DoneItems\":0,\"DoneCents\":0}}");
		var upgraded = GamerFarm.Core.SpareLedger.Load("sr-upgrade");
		bool wasMarked = upgraded.FirstLookDone;
		upgraded.Observe([7, 8], srNow);
		upgraded.Observe([7, 8, 9], srNow.AddHours(12));
		Check("first look: an update from 1.8.0 counts its first look's items as old once; one that came in since waits, and so do later ones",
			!wasMarked && upgraded.Approved && (upgraded.Received(7) < srNow.AddYears(-10)) && (upgraded.Received(8) == srNow) && (upgraded.Received(9) == srNow.AddHours(12)));
		upgraded.Save();
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		Check("first look: it's remembered over a restart - a later look doesn't make new items old", GamerFarm.Core.SpareLedger.Load("sr-upgrade") is { FirstLookDone: true } back
			&& (back.Received(9) == srNow.AddHours(12)));
		Check("first look: the setting's description says so",
			GamerFarm.Config.Settings.FindBot("SpareNewDays")!.Tooltip.Contains("Everything already in the inventory the first time it looks counts as old", StringComparison.Ordinal));

		// ── "Only sell if you get at least"
		var minRules = new GamerFarm.Core.SpareRules { On = true, MinSaleCents = 5, MaxPriceCents = 100 };
		// Sold for 0.05: listed at 0.04, the seller gets 0.02 - under 0.05.
		var cheapGems = SrPlan([SrCard(1), SrCard(2)], minRules, lowest: 5, median: 5);
		Check("minimum sale: an item that would pay under it goes to gems when its gems are worth anything",
			(cheapGems.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Gems) && cheapGems.Actions[0].Why.ToEnglish().Contains("under your 0.05 CAD minimum", StringComparison.Ordinal),
			cheapGems.Actions.FirstOrDefault()?.Why.ToEnglish() ?? "");
		var cheapNoGems = SrPlan([SrCard(1), SrCard(2)], minRules, lowest: 5, median: 5, gems: 0);
		Check("minimum sale: with no gems for it, it's kept and says why",
			(cheapNoGems.Actions.Count == 0) && (cheapNoGems.Decisions.Single(static d => d.Verdict == GamerFarm.Core.SpareVerdict.Keep).Why.ToEnglish() == "you'd get 0.02 CAD - under your 0.05 CAD minimum"));
		var cheapUnknown = SrPlan([SrCard(1), SrCard(2)], minRules, lowest: 5, median: 5, gems: null);
		Check("minimum sale: gem value not known yet - waits, never listed", (cheapUnknown.Actions.Count == 0) && (cheapUnknown.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 1));
		var cheapSellOnly = SrPlan([SrCard(1), SrCard(2)], new GamerFarm.Core.SpareRules { On = true, MinSaleCents = 5, Action = 2 }, lowest: 5, median: 5);
		Check("minimum sale: on \"sell only\" it's kept, never turned into gems", cheapSellOnly.Actions.Count == 0 && cheapSellOnly.Count(GamerFarm.Core.SpareVerdict.Keep) == 1);
		var enough = SrPlan([SrCard(1), SrCard(2)], minRules, lowest: 10, median: 10, sack: 100);
		Check("minimum sale: at or over it, it sells as before (0.09 pays 0.07)", (enough.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Sell) && (enough.Actions[0].ReceiveCents == 7));
		Check("minimum sale: 0.05 by default, in the account's own currency", (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()).MinSaleCents == 5)
			&& (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareMinSale = 12f }).MinSaleCents == 1200)
			&& (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareMinSale = 0f }).MinSaleCents == 0));
		GamerFarm.Core.SparePrices.Get = (_, _) => Task.FromResult<(string?, bool)>(("""{"success":true,"lowest_price":"CDN$ 0.05","volume":"9","median_price":"CDN$ 0.05"}""", true));
		var minOffer = new GamerFarm.Core.Seller.Offer(1, "Game", "Ninja", 5, 4, 2, $"{SG}-Ninja");
		(GamerFarm.Core.Seller.Offer? minPriced, GamerFarm.Core.Said minWhy) = await GamerFarm.Core.Seller.RepriceAsync(minOffer, SrCad, 0, 50, null, null, CancellationToken.None, null, 5);
		Check("minimum sale: priced again just before listing, still under it - kept, not listed", (minPriced == null) && minWhy.ToEnglish().Contains("minimum", StringComparison.Ordinal), minWhy.ToEnglish());

		// ── declined listings
		DateTime listedAt = srNow.AddHours(-13);
		GamerFarm.Core.OurListings.Entry Rec(ulong asset, string name, bool active = false, bool tracked = true) => new(asset, $"{SG}-{name}", 20, listedAt, tracked, active);
		GamerFarm.Core.Seller.Listing Up(ulong id, ulong asset, string name, bool waiting) => new(id, asset, $"{SG}-{name}", 20, listedAt, waiting);
		GamerFarm.Core.OurListings.History noSales = new([], DateTime.MinValue);
		var (judged, declinedNow) = GamerFarm.Core.OurListings.Judge([Rec(1, "A"), Rec(2, "B"), Rec(3, "C", active: true), Rec(4, "D", tracked: false), Rec(5, "E")],
			[Up(10, 2, "B", true), Up(11, 5, "E", false)], true, noSales, srNow);
		Check("declined: a listing that vanished while it still waited on the phone counts as declined - one that was up and is gone (sold, taken down) doesn't",
			declinedNow.Select(static e => e.AssetId).SequenceEqual([1ul]) && judged.Single(static e => e.AssetId == 3).Settled && judged.Single(static e => e.AssetId == 1).Settled,
			string.Join(",", declinedNow.Select(static e => e.AssetId)));
		Check("declined: still waiting on the phone - nothing decided yet; seen up - noted as up",
			judged.Single(static e => e.AssetId == 2) is { Settled: false, Active: false } && judged.Single(static e => e.AssetId == 5) is { Active: true, Settled: false });
		Check("declined: a record from before 1.8.1 is never taken for a declined one (whether it was ever up isn't known)",
			judged.Single(static e => e.AssetId == 4).Settled && declinedNow.All(static e => e.AssetId != 4));
		var (_, notWhole) = GamerFarm.Core.OurListings.Judge([Rec(1, "A")], [], false, noSales, srNow);
		var (_, tooNew) = GamerFarm.Core.OurListings.Judge([Rec(1, "A") with { At = srNow.AddMinutes(-3) }], [], true, noSales, srNow);
		Check("declined: nothing is judged from a list that may not be whole, nor a listing made minutes ago", (notWhole.Count == 0) && (tooNew.Count == 0));
		GamerFarm.Core.OurListings.Add("sr-decl", 21, $"{SG}-Ninja", 20, listedAt);
		GamerFarm.Core.OurListings.Add("sr-decl", 22, $"{SG}-Pirate", 20, listedAt);
		GamerFarm.Core.OurListings.Mark("sr-decl", Up(30, 22, "Pirate", true));   // confirmed by gamer.farm on the authenticator
		var reviewed = GamerFarm.Core.OurListings.Review("sr-decl", [], noSales, srNow);
		Check("declined: a listing gamer.farm confirmed itself is never taken for a declined one, and a review is saved",
			reviewed.Select(static e => e.AssetId).SequenceEqual([21ul]) && GamerFarm.Core.OurListings.Load("sr-decl").All(static e => e.Settled)
			&& (GamerFarm.Core.OurListings.Review("sr-decl", [], noSales, srNow).Count == 0));
		var memory = GamerFarm.Core.SpareListings.Load("sr-decl");
		memory.AddDecline($"{SG}-Ninja", 21, srNow.AddDays(-2));
		memory.Save();
		memory = GamerFarm.Core.SpareListings.Load("sr-decl");
		Check("declined: remembered by item - another copy of the same item isn't listed again for the days set, then it may be",
			(memory.DeclinedWhy(SrCard(99), 30, srNow)?.ToEnglish() == "you declined its listing on your phone - not listed again for 28 more day(s)")
			&& (memory.DeclinedWhy(SrCard(99), 30, srNow.AddDays(29)) == null) && (memory.DeclinedWhy(SrCard(99, "Other"), 30, srNow) == null));
		Check("declined: 0 days is never again", memory.DeclinedWhy(SrCard(99), 0, srNow.AddYears(3))?.ToEnglish() == "you declined its listing on your phone - never listed again");
		Func<GamerFarm.Core.SpareItem, GamerFarm.Core.Said?> noList = i => memory.DeclinedWhy(i, 30, srNow);
		var declinedSell = SrPlan([SrCard(1), SrCard(2)], new GamerFarm.Core.SpareRules { On = true }, sack: 100, declined: noList);
		Check("declined: an item that would have been listed is kept instead, and says why",
			(declinedSell.Actions.Count == 0) && declinedSell.Decisions.Any(static d => (d.Verdict == GamerFarm.Core.SpareVerdict.Keep) && d.Why.ToEnglish().StartsWith("you declined its listing", StringComparison.Ordinal)));
		var declinedGems = SrPlan([SrCard(1), SrCard(2)], new GamerFarm.Core.SpareRules { On = true }, sack: 900, declined: noList);
		Check("declined: one that turns into gems anyway still does - only listing is held back", declinedGems.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Gems);
		Check("declined: the setting is 30 days by default, 0 allowed", (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()).DeclinedDays == 30)
			&& (GamerFarm.Config.Settings.FindBot("SpareDeclinedDays") is { Min: 0 }));
		Check("declined: the log line names the item and its game", GamerFarm.Core.SpareRun.DeclinedSaid($"{SG}-Ninja", 30).ToEnglish().StartsWith("Ninja (", StringComparison.Ordinal)
			&& GamerFarm.Core.SpareRun.DeclinedSaid($"{SG}-Ninja", 30).ToEnglish().EndsWith("not listed again for 30 day(s)", StringComparison.Ordinal));

		// ── unsold listings step down a cent, never under the floor
		GamerFarm.Core.MarketPrice Mp(int lowest, int? median) => new(lowest, srNow, median, 10);
		Check("step down: a cent under our own last price (0.31 -> 0.30), whatever the rule would list it at", GamerFarm.Core.SpareListings.StepTo(31, Mp(31, 30), 80, 50) == 30);
		Check("step down: a cheaper real listing (0.27) - a cent under it", GamerFarm.Core.SpareListings.StepTo(31, Mp(27, 30), 80, 50) == 26);
		Check("step down: a dumped listing (0.10 while it sells for 0.30) is ignored - only a cent under ours", GamerFarm.Core.SpareListings.StepTo(31, Mp(10, 30), 80, 50) == 30);
		Check("step down: never under the floor (80% of 0.30 is 0.24) - a cheaper listing at 0.20 only takes it to 0.24",
			GamerFarm.Core.SpareListings.StepTo(25, Mp(20, 30), 80, 50) == 24);
		Check("step down: at the floor it stays up - no endless relisting", (GamerFarm.Core.SpareListings.StepTo(24, Mp(20, 30), 80, 50) == null)
			&& (GamerFarm.Core.SpareListings.StepTo(20, Mp(20, 30), 80, 50) == null));
		Check("step down: no sale lately, no real price - left up", GamerFarm.Core.SpareListings.StepTo(31, Mp(20, null), 80, 50) == null);
		Check("step down: the log line says the item, the days and both prices",
			GamerFarm.Core.SpareListings.StepSaid("Level ??? Ninja", 4, 31, 30, SrCad).ToEnglish() == "lowered Level ??? Ninja from 0.31 CAD to 0.30 CAD - unsold 4 days");
		var steps = GamerFarm.Core.SpareListings.Load("sr-step");
		steps.AddStep($"{SG}-Ninja", 31, 30, srNow);
		steps.Save();
		var capped = SrPlan([SrCard(1), SrCard(2)], new GamerFarm.Core.SpareRules { On = true, MaxPriceCents = 100 }, lowest: 32, median: 32, sack: 100,
			cap: i => GamerFarm.Core.SpareListings.Load("sr-step").StepOf(i.Hash, srNow));
		Check("step down: back in the inventory, it's listed at the step (0.30), not the day's price (0.31)",
			capped.Actions.Single() is { Verdict: GamerFarm.Core.SpareVerdict.Sell, ListCents: 30 }, $"{capped.Actions.FirstOrDefault()?.ListCents}");
		Check("step down: the item coming back isn't \"new\" - it's one of ours", GamerFarm.Core.SpareListings.Load("sr-step").CameBack($"{SG}-Ninja", srNow.AddHours(1))
			&& !GamerFarm.Core.SpareListings.Load("sr-step").CameBack($"{SG}-Other", srNow.AddHours(1)) && !GamerFarm.Core.SpareListings.Load("sr-step").CameBack($"{SG}-Ninja", srNow.AddDays(-1)));
		GamerFarm.Core.SpareListings.Listed("sr-step", $"{SG}-Ninja");
		Check("step down: listed again, the step is used up", GamerFarm.Core.SpareListings.Load("sr-step").StepCap($"{SG}-Ninja", srNow) == null);
		GamerFarm.Core.SparePrices.Get = (_, _) => Task.FromResult<(string?, bool)>(("""{"success":true,"lowest_price":"CDN$ 0.32","volume":"9","median_price":"CDN$ 0.32"}""", true));
		(GamerFarm.Core.Seller.Offer? stepPriced, _) = await GamerFarm.Core.Seller.RepriceAsync(minOffer with { Hash = $"{SG}-Ninja" }, SrCad, 0, 50, null, null, CancellationToken.None,
			new GamerFarm.Core.SpareListings.Step($"{SG}-Ninja", 31, 30, srNow), 0);
		Check("step down: priced again just before listing, it still goes up at the step", stepPriced?.BuyerCents == 30, $"{stepPriced?.BuyerCents}");
		Check("step down: the floor is 80% by default", (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()).FloorPct == 80)
			&& GamerFarm.Config.Settings.FindBot("SpareRelistFloorPct")!.Label == "Lowest relist price, of the recent sale price");
		string sellerSrc = File.ReadAllText(Path.Combine(srRepo, "src", "GamerFarm", "Core", "Seller.cs"));
		string runSrc = File.ReadAllText(Path.Combine(srRepo, "src", "GamerFarm", "Core", "SpareRun.cs"));
		Check("step down: spare items steps only its own listings (never one you listed by hand)",
			sellerSrc.Contains("OurListings.OursWithRecords(listings, OurListings.Load(bot.Name))", StringComparison.Ordinal) && runSrc.Contains("Seller.StepDownAsync(bot,", StringComparison.Ordinal));

		// ── a selling price that isn't a choice
		var oldChoice = new GamerFarm.Config.BotConfig { SpareSellPrice = 4 };
		bool sellMigrated = GamerFarm.Config.ConfigStore.MigrateSellPrice(oldChoice, "sr-sell");
		Check("selling price: a saved choice that isn't one becomes \"a cent under the real price\", once",
			sellMigrated && (oldChoice.SpareSellPrice == 0) && !GamerFarm.Config.ConfigStore.MigrateSellPrice(oldChoice, "sr-sell")
			&& !GamerFarm.Config.ConfigStore.MigrateSellPrice(new GamerFarm.Config.BotConfig { SpareSellPrice = 2 }, "sr-sell"));
		Check("selling price: only the four choices are offered, and anything else lists a cent under the real price",
			(GamerFarm.Config.Settings.FindBot("SpareSellPrice")!.Choices!.Split('|').Length == 4) && (GamerFarm.Core.ListingPrice.Choice(4) == 0)
			&& (GamerFarm.Core.ListingPrice.For(new GamerFarm.Core.MarketPrice(10, srNow, 30, 5), 4, 50).Cents == 29)
			&& (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareSellPrice = 4 }).SellPrice == 0));
		var srLang = new List<string>();
		foreach (string f in Directory.GetFiles(Path.Combine(srRepo, "src", "GamerFarm", "wwwroot", "lang"), "*.json")) {
			using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(f));
			string choices = doc.RootElement.GetProperty("settings").GetProperty("SpareSellPrice").GetProperty("choices").GetString() ?? "";
			if (choices.Contains("| 4", StringComparison.Ordinal) || (choices.Split('|').Length != 4)) {
				srLang.Add(Path.GetFileName(f));
			}
		}
		Check("selling price: every language offers the same four choices", srLang.Count == 0, string.Join(",", srLang));

		// ── human mode: spread out, a few a look
		var humanCfg = new GamerFarm.Config.BotConfig { LegitMode = true };
		Check("human mode: minutes between items, 3 to 20 by default; robots keep the seconds gap",
			(GamerFarm.Core.LiveSpareSteam.Gap(humanCfg) == (TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(20)))
			&& (GamerFarm.Core.LiveSpareSteam.Gap(new GamerFarm.Config.BotConfig()) == (TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(60)))
			&& (GamerFarm.Core.LiveSpareSteam.Gap(new GamerFarm.Config.BotConfig { LegitMode = true, SpareHumanGapMinMinutes = 30, SpareHumanGapMaxMinutes = 5 }).Hi == TimeSpan.FromMinutes(30)));
		Check("human mode: 3 items a look by default, robots keep their own number",
			(GamerFarm.Core.SpareRules.From(humanCfg).PerRun == 3) && (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { LegitMode = true, SpareHumanPerLook = 7 }).PerRun == 7)
			&& (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()).PerRun == 5));
		Check("human mode: its settings only show on a human-mode account",
			new[] { "SpareHumanGapMinMinutes", "SpareHumanGapMaxMinutes", "SpareHumanPerLook" }.All(static n => GamerFarm.Config.Settings.FindBot(n) is { Mode: "legit", Advanced: true })
			&& GamerFarm.Config.Settings.RangePairs.Contains(("SpareHumanGapMinMinutes", "SpareHumanGapMaxMinutes")));
		var orderSteam = new SpareOrderSteam();
		var orderLedger = GamerFarm.Core.SpareLedger.Load("sr-order");
		orderLedger.Approved = true;
		var gemsAndSells = new GamerFarm.Core.SparePlan([
			new(SrCard(1), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("g"), 20, 40),
			new(SrCard(2), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("g"), 19, 40),
			new(SrCard(3), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("s"), 10, 0, 9, 7),
			new(SrCard(4), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("s"), 9, 0, 8, 6)]);
		var orderDone = await GamerFarm.Core.SpareRun.ActAsync(gemsAndSells, new GamerFarm.Core.SpareRules { On = true, PerRun = 3 }, orderLedger, orderSteam, "sr-order",
			() => new DateTime(2026, 10, 13, 15, 0, 0, DateTimeKind.Local), CancellationToken.None);
		Check("human mode: each item waits after the one before - the listing after the gems too - and a look stops at its number",
			orderSteam.Events.SequenceEqual(["gems 1", "wait", "gems 2", "wait", "sell 3"]) && (orderDone.GemItems + orderDone.Sold == 3), string.Join(" | ", orderSteam.Events));

		// ── today's count right after a run
		string answer = GamerFarm.Core.SpareRun.Answer("sr-order", new GamerFarm.Core.SpareRun.Look(gemsAndSells, SrCad, [], new HashSet<ulong>(), orderLedger,
			new GamerFarm.Core.SpareRules { On = true, PerRun = 3, DailyItems = 10 }), orderDone, []);
		bool orderToday = orderLedger.Day == DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
		Check("today's count: said after the run, with what it just did in it (not \"0 of 10\")",
			!orderToday || (answer.Contains("today: 3 of 10 item(s)", StringComparison.Ordinal) && (answer.IndexOf("done - ", StringComparison.Ordinal) < answer.IndexOf("today:", StringComparison.Ordinal))), answer);
		var todayLedger = GamerFarm.Core.SpareLedger.Load("sr-today");
		todayLedger.Approved = true;
		var todayDone = await GamerFarm.Core.SpareRun.ActAsync(gemsAndSells, new GamerFarm.Core.SpareRules { On = true, PerRun = 10 }, todayLedger, new SpareOrderSteam(), "sr-today",
			static () => DateTime.Now, CancellationToken.None);
		string todayAnswer = GamerFarm.Core.SpareRun.Answer("sr-today", new GamerFarm.Core.SpareRun.Look(gemsAndSells, SrCad, [], new HashSet<ulong>(), todayLedger,
			new GamerFarm.Core.SpareRules { On = true, DailyItems = 10 }), todayDone, []);
		Check("today's count: 4 done, 4 counted", todayAnswer.Contains("today: 4 of 10 item(s)", StringComparison.Ordinal), todayAnswer);

		// ── game names instead of "app 270310"
		using (var invDoc = System.Text.Json.JsonDocument.Parse("""
			{"assets":[{"assetid":"501","classid":"1","instanceid":"0","amount":"1"}],
			 "descriptions":[{"classid":"1","instanceid":"0","market_fee_app":"999971","market_hash_name":"999971-Rover","name":"Rover","type":"Trading Card","tradable":1,"marketable":1,
			   "tags":[{"category":"Game","internal_name":"app_999971","localized_category_name":"Game","localized_tag_name":"Spacebase Made Up"},
			           {"category":"item_class","internal_name":"item_class_2","localized_tag_name":"Trading Card"}]}]}
			""")) {
			var inv = new GamerFarm.Core.InventoryContents { Complete = true };
			inv.Assets.Add(invDoc.RootElement.GetProperty("assets")[0].Clone());
			inv.Descriptions["1_0"] = invDoc.RootElement.GetProperty("descriptions")[0].Clone();
			bool knownBefore = GamerFarm.Core.GameNames.IsKnown(999971);
			var read = GamerFarm.Core.Spare.Read(inv);
			Check("game names: an item's own Game tag names its game - no \"app 999971\"",
				!knownBefore && (read.Single().Kind == GamerFarm.Core.SpareKind.Card) && (GamerFarm.Core.GameNames.Of(999971) == "Spacebase Made Up"), GamerFarm.Core.GameNames.Of(999971));
		}

		// ── "Look every" moves a look already planned
		int everyHours = 12;
		var timer = new GamerFarm.Core.LookTimer(() => everyHours, 1.0, 1.0);
		bool dueAtStart = timer.Due(srNow);
		timer.Looked(srNow);
		DateTime at12 = timer.Next;
		everyHours = 1;
		Check("look every: changed from 12 to 1 hour, the next look moves to an hour after the last - straight away",
			dueAtStart && (at12 == srNow.AddHours(12)) && (timer.Next == srNow.AddHours(1)) && timer.Due(srNow.AddHours(1)) && !timer.Due(srNow.AddMinutes(59)));
		timer.LookAt(srNow.AddMinutes(10));
		Check("look every: a sooner look (Steam didn't answer, more to do) comes first, never a later one",
			(timer.Next == srNow.AddMinutes(10)) && (timer.Wait(srNow, TimeSpan.FromMinutes(1)) == TimeSpan.FromMinutes(1)));
		var spread = new GamerFarm.Core.LookTimer(() => 12, 0.75, 1.25);
		spread.Looked(srNow);
		Check("look every: it still varies, inside three quarters to one and a quarter of the hours", (spread.Next >= srNow.AddHours(9)) && (spread.Next <= srNow.AddHours(15)));
		string modulesSrc = File.ReadAllText(Path.Combine(srRepo, "src", "GamerFarm", "Modules", "SpareItems.cs"));
		string pointsSrc = File.ReadAllText(Path.Combine(srRepo, "src", "GamerFarm", "Modules", "PointsSpender.cs"));
		Check("look every: spare items, booster packs and Steam Points all follow the setting as it is now",
			modulesSrc.Contains("new LookTimer(() => Math.Clamp(Bot.Cfg.SpareRunHours", StringComparison.Ordinal)
			&& modulesSrc.Contains("new LookTimer(() => Math.Clamp(Bot.Cfg.BoosterCheckHours", StringComparison.Ordinal)
			&& pointsSrc.Contains("new(() => Math.Clamp(bot.Cfg.PointsCheckEveryHours", StringComparison.Ordinal) && !pointsSrc.Contains("_next", StringComparison.Ordinal));

		// ── wording: spare items aren't only cards
		Check("wording: \"listed 9 item(s)\", never \"duplicate card(s)\"", !sellerSrc.Contains("duplicate card(s)", StringComparison.Ordinal)
			&& sellerSrc.Contains("\"listed {0} item(s) · {1} if they all sell\"", StringComparison.Ordinal)
			&& !sellerSrc.Contains("{0}: Steam wouldn't say which cards are in a waiting trade", StringComparison.Ordinal));

		// ── pricing: likely spares first, and how long it has to go
		GamerFarm.Core.SparePrices.Keep(new GamerFarm.Core.SparePrices.Game(SG, 1, srNow.Ticks, new Dictionary<string, GamerFarm.Core.SparePrices.Row> {
			[$"{SG}-Dear"] = new(400, GamerFarm.Core.SpareKind.Card), [$"{SG}-Cheap"] = new(6, GamerFarm.Core.SpareKind.Card), [$"{SG}-Mid"] = new(30, GamerFarm.Core.SpareKind.Card),
			[$"{SG}-Nobody"] = new(0, GamerFarm.Core.SpareKind.Card) }));
		var waiting = new GamerFarm.Core.SparePlan([
			new(SrCard(1, "Dear"), GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("x")),
			new(SrCard(2, "Mid"), GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("x")),
			new(SrCard(3, "Cheap"), GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("x")),
			new(SrCard(4, "Cheap"), GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("x")),
			new(SrCard(5, "Nobody"), GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("x")),
			new(SrCard(6, "Needed"), GamerFarm.Core.SpareVerdict.NotSpare, new GamerFarm.Core.Said("x")),
			new(SrCard(7, "New"), GamerFarm.Core.SpareVerdict.Protected, new GamerFarm.Core.Said("x"))]);
		var noRate = GamerFarm.Core.SpareRun.PricingOrder(waiting, SrCad, new GamerFarm.Core.SpareRules { On = true, MaxPriceCents = 45 });
		GamerFarm.Core.WalletRate.Observe(SrCad, "1-r1", 10, 14, DateTime.UtcNow);
		GamerFarm.Core.WalletRate.Observe(SrCad, "1-r2", 20, 28, DateTime.UtcNow);
		GamerFarm.Core.WalletRate.Observe(SrCad, "1-r3", 50, 70, DateTime.UtcNow);
		var order = GamerFarm.Core.SpareRun.PricingOrder(waiting, SrCad, new GamerFarm.Core.SpareRules { On = true, MaxPriceCents = 45 });
		Check("pricing: only a spare whose converted price is near the limit is asked in its own currency (0.30 dollars is 0.42 at 1.40, limit 0.45) - each name once, nothing that can't be spare, nothing nobody sells",
			order.Select(static i => i.Name).SequenceEqual(["Mid"]) && (noRate.Count == 0), string.Join(",", order.Select(static i => i.Name)));
		GamerFarm.Core.WalletRate.Reset();
		Check("pricing: the preview says how far it has to go", GamerFarm.Core.SpareRun.PricingSaid(146, 10).ToEnglish() == "still pricing 146 item(s) - about 25 min");
		string pricingPreview = GamerFarm.Core.SpareRun.Preview("sr-price", new GamerFarm.Core.SpareRun.Look(waiting, SrCad, [], new HashSet<ulong>(), GamerFarm.Core.SpareLedger.Load("sr-price"),
			new GamerFarm.Core.SpareRules { On = true }, 146));
		Check("pricing: shown in spare preview while items still wait for a price", pricingPreview.Contains("still pricing 146 item(s) - about", StringComparison.Ordinal), pricingPreview);

		// ── keep 0 with cards from finished badges
		GamerFarm.Config.BotConfig zeroCfg = new();
		string? zeroSet = GamerFarm.Config.Settings.Apply(zeroCfg, GamerFarm.Config.Settings.FindBot("SpareKeepCopies")!, "0");
		var zeroRules = GamerFarm.Core.SpareRules.From(zeroCfg);
		var lastFinished = SrPlan([SrCard(1)], zeroRules, lowest: 10, median: 10, sack: 900);
		var lastNeeded = SrPlan([SrCard(1)], zeroRules, lowest: 10, median: 10, sack: 900, levels: new Dictionary<uint, int> { [SG] = 4 });
		Check("keep 0: \"Cards from finished badges\" with keep 0 lets the last copy of a finished badge's card go; a card a badge still needs stays",
			(zeroCfg.SpareKeepCopies == 0) && zeroCfg.SpareMaxedBadgeCards && (lastFinished.Actions.Count == 1)
			&& (lastNeeded.Actions.Count == 0) && (lastNeeded.Decisions.Single().Verdict == GamerFarm.Core.SpareVerdict.NotSpare), zeroSet ?? "");

		// ── foils only with "Foil cards too"
		var foilOff = SrPlan([SrCard(1, foil: true), SrCard(2, foil: true)], zeroRules);
		var foilOn = SrPlan([SrCard(1, foil: true), SrCard(2, foil: true)], GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareKeepCopies = 0, SpareFoils = true }));
		Check("foils: never spare unless \"Foil cards too\" is on, even with keep 0", (foilOff.Actions.Count == 0) && (foilOn.Actions.Count == 2));

		// ── the new settings are listed, with their defaults
		var srDefaults = new GamerFarm.Config.BotConfig();
		string[] srNew = ["SpareMinSale", "SpareDeclinedDays", "SpareRelistFloorPct", "SpareHumanGapMinMinutes", "SpareHumanGapMaxMinutes", "SpareHumanPerLook"];
		Check("settings: the new spare items settings are listed per account, with their defaults",
			srNew.All(static n => GamerFarm.Config.Settings.FindBot(n) is { Part: GamerFarm.Config.Settings.SecSpare })
			&& (Math.Abs(srDefaults.SpareMinSale - 0.05f) < 0.0001f) && (srDefaults.SpareDeclinedDays == 30) && (srDefaults.SpareRelistFloorPct == 80)
			&& (srDefaults.SpareHumanGapMinMinutes == 3) && (srDefaults.SpareHumanGapMaxMinutes == 20) && (srDefaults.SpareHumanPerLook == 3));

		// ── turned off, held or its day over part way: nothing more happens to gems, sacks or listings
		GamerFarm.Core.SpareItem offGems = new(1, 753, GamerFarm.Core.SpareKind.Gems, "753-Gems", "Gems", true, true, 2500);
		GamerFarm.Core.SpareItem offSack = new(2, 753, GamerFarm.Core.SpareKind.GemSack, "753-Sack of Gems", "Sack of Gems", true, true);
		var offRules = GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig());
		var offLedger = GamerFarm.Core.SpareLedger.Load("sr-off");
		offLedger.Approved = false;
		var offSteam = new SackSteam();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([offGems, offSack], 3, 0, "otheracct", offSteam, _ => null, offRules, offLedger, () => DateTime.Now, "sr-off", CancellationToken.None);
		Check("turned off: gems aren't packed into sacks and no sack is sent", offSteam.Events.Count == 0, string.Join(" | ", offSteam.Events));
		var onLedger = GamerFarm.Core.SpareLedger.Load("sr-on");
		onLedger.Approved = true;
		var heldSack = new SackSteam { Held = true };
		await GamerFarm.Core.SpareRun.GemsAfterAsync([offGems, offSack], 3, 0, "otheracct", heldSack, _ => null, offRules, onLedger, () => DateTime.Now, "sr-on", CancellationToken.None);
		Check("held by scam watch: gems aren't packed either, and no sack is sent", heldSack.Events.Count == 0, string.Join(" | ", heldSack.Events));
		var dayEnds = new SackSteam { AfterPack = s => s.MayAct = false };
		await GamerFarm.Core.SpareRun.GemsAfterAsync([offGems, offSack], 3, 0, "otheracct", dayEnds, _ => null, offRules, onLedger, () => DateTime.Now, "sr-on", CancellationToken.None);
		Check("human mode: its day ended after packing - the sack isn't sent", dayEnds.Events.SequenceEqual(["pack"]), string.Join(" | ", dayEnds.Events));
		var turnedOff = new SackSteam { AfterPack = _ => onLedger.Approved = false };
		await GamerFarm.Core.SpareRun.GemsAfterAsync([offGems, offSack], 3, 0, "otheracct", turnedOff, _ => null, offRules, onLedger, () => DateTime.Now, "sr-on", CancellationToken.None);
		Check("turned off after packing: the sack isn't sent", turnedOff.Events.SequenceEqual(["pack"]), string.Join(" | ", turnedOff.Events));
		onLedger.Approved = true;
		GamerFarm.Core.Seller.Listing StepUp(ulong id) => new(id, id + 100, $"{SG}-Step{id}", 26, srNow.AddDays(-8), false);
		List<GamerFarm.Core.Seller.Step> fiveSteps = [.. Enumerable.Range(1, 5).Select(i => new GamerFarm.Core.Seller.Step(StepUp((ulong) i), 31, 30))];
		var removed = new List<ulong>();
		Task<bool> Remove(GamerFarm.Core.Seller.Listing l, CancellationToken _) { removed.Add(l.Id); return Task.FromResult(true); }
		int stepPauses = 0;
		Task<bool> StepPause(CancellationToken _) { stepPauses++; return Task.FromResult(true); }
		await GamerFarm.Core.Seller.StepDownEachAsync(fiveSteps, () => new GamerFarm.Core.Said("Spare items was turned off"), null, StepPause, Remove, CancellationToken.None);
		Check("turned off: no unsold listing is taken down", removed.Count == 0);
		int asked = 0;
		await GamerFarm.Core.Seller.StepDownEachAsync(fiveSteps, () => asked++ >= 2 ? new GamerFarm.Core.Said("held") : null, null, StepPause, Remove, CancellationToken.None);
		Check("turned off part way: asked again before each one - the rest stay up", removed.SequenceEqual([1ul, 2ul]), string.Join(",", removed));

		// ── human mode: taking listings down keeps the look's number and its minutes-long gap
		removed.Clear();
		stepPauses = 0;
		var stepBudget = new GamerFarm.Core.LookBudget(3, true);
		await GamerFarm.Core.Seller.StepDownEachAsync(fiveSteps, () => null, stepBudget, StepPause, Remove, CancellationToken.None);
		Check("human mode: 3 left in the look - 3 come down, each after the human-mode gap", (removed.Count == 3) && (stepPauses == 3) && (stepBudget.Left == 0), $"removed {removed.Count}, waits {stepPauses}");
		removed.Clear();
		stepPauses = 0;
		await GamerFarm.Core.Seller.StepDownEachAsync(fiveSteps, () => null, new GamerFarm.Core.LookBudget(0, true), StepPause, Remove, CancellationToken.None);
		Check("human mode: the look's number already used by its items - nothing comes down", (removed.Count == 0) && (stepPauses == 0));
		Check("human mode: a look's number and gap only on a human-mode account, the rest of its number after its items",
			(GamerFarm.Core.LookBudget.After(false, 3, 1) == null) && GamerFarm.Core.LookBudget.After(true, 3, 1) is { Left: 2, Acted: true }
			&& GamerFarm.Core.LookBudget.After(true, 3, 0) is { Left: 3, Acted: false } && GamerFarm.Core.LookBudget.After(true, 3, 5) is { Left: 0 });
		Check("human mode: taking listings down waits the human-mode gap (minutes), not seconds",
			runSrc.Contains("bot.Cfg.LegitMode ? steam.PauseAsync : null", StringComparison.Ordinal));

		// ── human mode: packing and moving sacks count against the look, with the gap
		var sackOrder = new SackSteam();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([offGems, offSack], 3, 0, "otheracct", sackOrder, _ => null, offRules, onLedger, () => DateTime.Now, "sr-on", CancellationToken.None,
			new GamerFarm.Core.LookBudget(3, true));
		Check("human mode: packing and sending a sack each wait the gap after the look's items", sackOrder.Events.SequenceEqual(["wait", "pack", "wait", "send"]), string.Join(" | ", sackOrder.Events));
		var sackLimited = new SackSteam();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([offGems, offSack], 3, 0, "otheracct", sackLimited, _ => null, offRules, onLedger, () => DateTime.Now, "sr-on", CancellationToken.None,
			new GamerFarm.Core.LookBudget(1, true));
		Check("human mode: one left in the look - the gems are packed, the sack waits for the next look", sackLimited.Events.SequenceEqual(["wait", "pack"]), string.Join(" | ", sackLimited.Events));
		var sackSold = new SackSteam();
		var sackSale = new GamerFarm.Core.SpareDecision(offSack, GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("sack of gems"), 40, 0, 39, 34);
		var sackSellLedger = GamerFarm.Core.SpareLedger.Load("sr-sack-sell");
		sackSellLedger.Approved = true;
		await GamerFarm.Core.SpareRun.GemsAfterAsync([offSack], 4, 0, "", sackSold, _ => sackSale, new GamerFarm.Core.SpareRules { On = true, DailyValueCents = 1000 }, sackSellLedger,
			() => DateTime.Now, "sr-sack", CancellationToken.None, new GamerFarm.Core.LookBudget(3, true));
		Check("human mode: listing a sack waits the gap too", sackSold.Events.SequenceEqual(["wait", "sell"]), string.Join(" | ", sackSold.Events));
		var robotSack = new SackSteam();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([offGems, offSack], 3, 0, "otheracct", robotSack, _ => null, offRules, onLedger, () => DateTime.Now, "sr-on", CancellationToken.None);
		Check("robot: packing and sending as before", robotSack.Events.SequenceEqual(["pack", "send"]), string.Join(" | ", robotSack.Events));

		// ── a step is only a ceiling while the market hasn't gone up, and never under the floor
		var roseStep = new GamerFarm.Core.SpareListings.Step($"{SG}-Rose", 31, 30, srNow);
		bool stepDropped = false;
		GamerFarm.Core.SparePrices.Get = (_, _) => Task.FromResult<(string?, bool)>(("""{"success":true,"lowest_price":"CDN$ 0.50","volume":"20","median_price":"CDN$ 0.50"}""", true));
		(GamerFarm.Core.Seller.Offer? roseTo, _) = await GamerFarm.Core.Seller.RepriceAsync(new GamerFarm.Core.Seller.Offer(10, "g", "c", 0, 0, 0, $"{SG}-Rose"), SrCad, 0, 50, null, null,
			CancellationToken.None, roseStep, 5, 80, () => stepDropped = true);
		Check("step down: the market went up (0.31 -> 0.50) - it lists at today's price (0.49), never at the old step (0.30) nor under 80% of the real price, and the step goes",
			(roseTo is { BuyerCents: 49 }) && stepDropped, $"buyer={roseTo?.BuyerCents} dropped={stepDropped}");
		var roseSteps = GamerFarm.Core.SpareListings.Load("sr-rose");
		roseSteps.AddStep($"{SG}-Rose", 31, 30, srNow);
		roseSteps.Save();
		GamerFarm.Core.SpareListings.Forget("sr-rose", $"{SG}-Rose");
		Check("step down: a step the market went past is forgotten", GamerFarm.Core.SpareListings.Load("sr-rose").StepOf($"{SG}-Rose", srNow) == null);
		var rosePlan = SrPlan([SrCard(1), SrCard(2)], new GamerFarm.Core.SpareRules { On = true, MaxPriceCents = 100 }, lowest: 50, median: 50, sack: 100, cap: _ => roseStep);
		Check("step down: the plan agrees - 0.49 at today's price, not 0.30", rosePlan.Actions.Single() is { Verdict: GamerFarm.Core.SpareVerdict.Sell, ListCents: 49 }, $"{rosePlan.Actions.FirstOrDefault()?.ListCents}");
		var deepStep = new GamerFarm.Core.SpareListings.Step($"{SG}-Rose", 31, 20, srNow);
		Check("step down: a step under today's floor goes up at the floor (80% of 0.32 is 0.26), never under it",
			GamerFarm.Core.SpareListings.Capped(31, new GamerFarm.Core.MarketPrice(32, srNow, 32, 10), deepStep, 80) == 26);
		Check("step down: the market went down a little, under the old price - the step holds", GamerFarm.Core.SpareListings.Capped(31, new GamerFarm.Core.MarketPrice(32, srNow, 32, 10), roseStep, 80) == 30
			&& (GamerFarm.Core.SpareListings.Capped(32, new GamerFarm.Core.MarketPrice(33, srNow, 33, 10), roseStep, 80) == null));
		bool stepOk = true;
		string stepBad = "";
		for (int median = 3; (median <= 400) && stepOk; median++) {
			for (int lowest = 0; (lowest <= 450) && stepOk; lowest += 7) {
				for (int start = 3; (start <= 450) && stepOk; start += 5) {
					int buyer = start;

					for (int n = 0; ; n++) {
						int got = GamerFarm.Core.Seller.ReceiveFor(buyer);

						if (got <= 0) {
							break;
						}

						int ours = got + GamerFarm.Core.Seller.FeesFor(got);
						int? to = GamerFarm.Core.SpareListings.StepTo(ours, new GamerFarm.Core.MarketPrice(lowest, srNow, median, 5), 80, 50);

						if (to is null) {
							break;
						}

						int floor = Math.Max(3, (int) Math.Ceiling(median * 0.8m));

						if ((to < floor) || (to >= ours) || (n > 1000)) {
							stepOk = false;
							stepBad = $"median {median}, lowest {lowest}, start {start}: {ours} -> {to}";

							break;
						}

						buyer = to.Value;
					}
				}
			}
		}

		Check("step down: never under the floor, and always ends (every price from 0.03 to 4.00)", stepOk, stepBad);

		// ── the price a step starts from is what a buyer paid, as listed
		var paidListing = new GamerFarm.Core.Seller.Listing(40, 400, $"{SG}-Paid", 27, srNow.AddDays(-8), false);
		Check("step down: starts from the buyer's price as it was listed (0.31), not one worked back from what you get (0.30)",
			(GamerFarm.Core.OurListings.BuyerPrice(paidListing, new GamerFarm.Core.OurListings.Entry(400, $"{SG}-Paid", 27, srNow.AddDays(-8), true, true, false, 31)) == 31)
			&& (GamerFarm.Core.OurListings.BuyerPrice(paidListing with { BuyerCents = 31 }, null) == 31)
			&& (GamerFarm.Core.OurListings.BuyerPrice(paidListing, new GamerFarm.Core.OurListings.Entry(400, $"{SG}-Paid", 27, srNow.AddDays(-8))) == 30));
		GamerFarm.Core.OurListings.Add("sr-paid", 400, $"{SG}-Paid", 27, srNow.AddDays(-8), 31);
		Check("step down: the buyer's price is written down with each listing", GamerFarm.Core.OurListings.OursWithRecords([paidListing], GamerFarm.Core.OurListings.Load("sr-paid"))
			.Single().Entry.BuyerCents == 31);
		Check("step down: listing writes it down", sellerSrc.Contains("OurListings.Add(bot.Name, offer.AssetId, offer.Hash, offer.YouGetCents, DateTime.UtcNow, offer.BuyerCents)", StringComparison.Ordinal)
			&& sellerSrc.Contains("int ours = OurListings.BuyerPrice(l, record);", StringComparison.Ordinal));

		// ── an update from 1.8.0 keeps what 1.8.0 saw arriving after its own first look
		File.WriteAllText(Path.Combine(srRoot, "config", "state", "spare-sr-up2.json"),
			$"{{\"Seen\":{{\"111\":{new DateTimeOffset(srNow.AddDays(-10)).ToUnixTimeSeconds()},\"112\":{new DateTimeOffset(srNow.AddDays(-10)).ToUnixTimeSeconds()},\"222\":{new DateTimeOffset(srNow.AddDays(-1)).ToUnixTimeSeconds()}}},\"Approved\":true,\"PreviewPosted\":true,\"Day\":\"\",\"DoneItems\":0,\"DoneCents\":0}}");
		var up2 = GamerFarm.Core.SpareLedger.Load("sr-up2");
		up2.Observe([111, 112, 222, 333], srNow);
		Check("first look: an update from 1.8.0 makes only its first look's items old - one it saw come in yesterday still waits its days, one new since waits from now",
			(up2.Received(111) < srNow.AddYears(-10)) && (up2.Received(112) < srNow.AddYears(-10)) && (up2.Received(222) == srNow.AddDays(-1)) && (up2.Received(333) == srNow),
			$"222={up2.Received(222):u} 333={up2.Received(333):u}");

		// ── sold between two looks is a sale, not a decline
		var soldEntry = new GamerFarm.Core.OurListings.Entry(7, $"{SG}-Sold", 20, srNow.AddHours(-12), Tracked: true);
		var soldHistory = new GamerFarm.Core.OurListings.History([new(0, $"{SG}-Sold", 20, srNow.AddHours(-11))], DateTime.MinValue);
		var (soldEntries, soldDeclined) = GamerFarm.Core.OurListings.Judge([soldEntry], [], true, soldHistory, srNow);
		Check("declined: confirmed on the phone and sold before the next look - a sale, not a decline", (soldDeclined.Count == 0) && soldEntries.Single() is { Settled: true, Active: true });
		var (unreadEntries, unreadDeclined) = GamerFarm.Core.OurListings.Judge([soldEntry], [], true, null, srNow);
		Check("declined: the market history couldn't be read - nothing judged yet", (unreadDeclined.Count == 0) && (unreadEntries.Single() == soldEntry));
		var (_, neverDeclined) = GamerFarm.Core.OurListings.Judge([soldEntry], [], true, noSales, srNow);
		Check("declined: not sold, never seen up - declined", neverDeclined.Count == 1);
		var (_, otherSale) = GamerFarm.Core.OurListings.Judge([soldEntry], [], true,
			new GamerFarm.Core.OurListings.History([new(0, $"{SG}-Sold", 20, srNow.AddDays(-3)), new(0, $"{SG}-Sold", 35, srNow.AddHours(-1))], DateTime.MinValue), srNow);
		Check("declined: a sale of the same card from before it was listed, or at another price, isn't this one", otherSale.Count == 1);
		var (_, twoListed) = GamerFarm.Core.OurListings.Judge([soldEntry, soldEntry with { AssetId = 8 }], [], true, soldHistory, srNow);
		Check("declined: one sale settles one listing, not two", twoListed.Count == 1);
		var (_, pastHistory) = GamerFarm.Core.OurListings.Judge([soldEntry], [], true, new GamerFarm.Core.OurListings.History([], srNow.AddHours(-2)), srNow);
		Check("declined: older than the history reaches back - can't be told, counted declined the safe way round", pastHistory.Count == 1);
		GamerFarm.Core.OurListings.History? parsedHistory = GamerFarm.Core.Seller.ParseHistory($$"""
			{"success":true,"pagesize":100,"total_count":3,"start":0,
			 "assets":{"753":{"6":{"9001":{"id":"9001","appid":753,"contextid":"6","market_hash_name":"{{SG}}-Sold"} } } },
			 "events":[{"listingid":"5001","event_type":3,"time_event":{{new DateTimeOffset(srNow.AddHours(-11)).ToUnixTimeSeconds()}},"time_event_fraction":0,"steamid_actor":"1","date_event":"x"},
			           {"listingid":"5001","event_type":2,"time_event":{{new DateTimeOffset(srNow.AddHours(-12)).ToUnixTimeSeconds()}},"time_event_fraction":0,"steamid_actor":"1","date_event":"x"},
			           {"listingid":"5002","event_type":1,"time_event":{{new DateTimeOffset(srNow.AddHours(-13)).ToUnixTimeSeconds()}},"time_event_fraction":0,"steamid_actor":"1","date_event":"x"}],
			 "purchases":{},
			 "listings":{"5001":{"listingid":"5001","price":20,"fee":3,"original_price":20,"asset":{"currency":0,"appid":753,"contextid":"6","id":"9001","amount":"0"} },
			             "5002":{"listingid":"5002","price":9,"fee":2,"original_price":9,"asset":{"currency":0,"appid":753,"contextid":"6","id":"9002","amount":"1"} } } }
			""");
		Check("market history: Steam's answer read - only the sale counts, its card named from the assets",
			parsedHistory is { Covers: var cv } && (cv == DateTime.MinValue) && (parsedHistory.Sales.Single() is { Hash: var sh, YouGetCents: 20, AssetId: 9001 } && (sh == $"{SG}-Sold"))
			&& (parsedHistory.Sales[0].At == srNow.AddHours(-11)), string.Join(",", parsedHistory?.Sales.Select(static s => s.ToString()) ?? []));
		Check("market history: a page that isn't Steam's answer is unreadable (nothing judged)", (GamerFarm.Core.Seller.ParseHistory("<html>") == null)
			&& (GamerFarm.Core.Seller.ParseHistory("""{"success":false}""") == null) && (GamerFarm.Core.Seller.ParseHistory(null) == null));
		Check("market history: more than a page - says how far back it reaches",
			GamerFarm.Core.Seller.ParseHistory("""{"success":true,"total_count":500,"events":[{"listingid":"1","event_type":1,"time_event":1700000000}],"listings":{},"assets":{}}""")?.Covers
			== DateTimeOffset.FromUnixTimeSeconds(1700000000).UtcDateTime);
		Check("market history: read only when there's a listing to judge", runSrc.Contains("OurListings.Undecided(bot.Name) || OurListings.Gone(ours, listings, now) ? await Seller.HistoryAsync(bot, ct)", StringComparison.Ordinal));

		// ── listings Steam holds off the market are read too
		List<GamerFarm.Core.Seller.Listing>? heldListings = GamerFarm.Core.Seller.ParseListings($$"""
			{"success":true,"pagesize":100,"total_count":3,"start":0,"num_active_listings":1,
			 "listings":[{"listingid":"1","time_created":1700000000,"price":26,"fee":4,"asset":{"id":"11","market_hash_name":"{{SG}}-Up"} }],
			 "listings_on_hold":[{"listingid":"2","time_created":1700000000,"price":27,"fee":4,"asset":{"id":"12","market_hash_name":"{{SG}}-Held"} }],
			 "listings_to_confirm":[{"listingid":"3","time_created":1700000000,"price":8,"fee":2,"asset":{"id":"13","market_hash_name":"{{SG}}-Wait"} }],
			 "buy_orders":[]}
			""");
		Check("listings: up, held by Steam and waiting on the phone are all read, each with what a buyer pays",
			(heldListings?.Count == 3) && heldListings.Single(static l => l.Id == 2) is { OnHold: true, AwaitingConfirmation: false, BuyerCents: 31, YouGetCents: 27 }
			&& heldListings.Single(static l => l.Id == 3) is { AwaitingConfirmation: true, OnHold: false } && heldListings.Single(static l => l.Id == 1) is { OnHold: false, BuyerCents: 30 },
			string.Join(",", heldListings?.Select(static l => l.ToString()) ?? []));
		Check("listings: only held listings in the answer still counts as an answer", GamerFarm.Core.Seller.ParseListings("""{"success":true,"listings_on_hold":[]}""") is { Count: 0 }
			&& (GamerFarm.Core.Seller.ParseListings("""{"success":true}""") == null));
		var heldRecord = new GamerFarm.Core.OurListings.Entry(12, $"{SG}-Held", 27, srNow.AddHours(-12), Tracked: true);
		var (heldJudged, heldDeclined) = GamerFarm.Core.OurListings.Judge([heldRecord], heldListings!, true, null, srNow);
		Check("listings: one Steam holds off the market is ours, confirmed - never taken for declined", (heldDeclined.Count == 0) && heldJudged.Single() is { Active: true, Settled: false });
		Check("listings: one Steam holds isn't stepped down or relisted (nobody can buy it yet)",
			sellerSrc.Contains("!p.Listing.AwaitingConfirmation && !p.Listing.OnHold", StringComparison.Ordinal) && sellerSrc.Contains("!l.AwaitingConfirmation && !l.OnHold", StringComparison.Ordinal));

		// ── no other copy is listed while one of ours still waits on the phone or isn't judged yet
		var waitingFor = GamerFarm.Core.OurListings.WaitingWhy([new(50, $"{SG}-Ninja", 20, srNow.AddMinutes(-6), Tracked: true)]);
		var whileWaiting = SrPlan([SrCard(1), SrCard(2)], new GamerFarm.Core.SpareRules { On = true }, sack: 100, declined: waitingFor);
		Check("declined: a copy listed minutes ago and not judged yet - another copy isn't listed until it is",
			(whileWaiting.Actions.Count == 0) && whileWaiting.Decisions.Any(static d => (d.Verdict == GamerFarm.Core.SpareVerdict.Keep) && d.Why.ToEnglish().StartsWith("a listing of it is still waiting on your phone", StringComparison.Ordinal)));
		var afterSettled = GamerFarm.Core.OurListings.WaitingWhy([new(50, $"{SG}-Ninja", 20, srNow.AddMinutes(-6), Tracked: true, Active: true),
			new(51, $"{SG}-Ninja", 20, srNow.AddDays(-2), Tracked: true, Settled: true), new(52, $"{SG}-Ninja", 20, srNow.AddDays(-2))]);
		Check("declined: once it's up (or settled), other copies may be listed again", SrPlan([SrCard(1), SrCard(2)], new GamerFarm.Core.SpareRules { On = true }, sack: 100, declined: afterSettled)
			.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Sell);
		Check("declined: the plan keeps to it", runSrc.Contains("memory.DeclinedWhy(i, rules.DeclinedDays, now) ?? waiting(i)", StringComparison.Ordinal));

		// ── a 1.8.0 listing record still loads, and is never taken for a declined one
		File.WriteAllText(Path.Combine(srRoot, "config", "state", "listed-sr-old.json"), """[{"AssetId":5,"Hash":"100-Card","YouGetCents":20,"At":"2026-10-01T00:00:00Z"}]""");
		var oldRecords = GamerFarm.Core.OurListings.Load("sr-old");
		var (oldJudged, oldDeclined) = GamerFarm.Core.OurListings.Judge(oldRecords, [], true, noSales, srNow);
		Check("declined: a record from 1.8.0 loads, and gone is settled - never declined", (oldRecords.Count == 1) && !oldRecords[0].Tracked && (oldRecords[0].BuyerCents == 0)
			&& (oldDeclined.Count == 0) && oldJudged[0].Settled);
	} finally {
		GamerFarm.Log.Published -= srOnHeard;
		GamerFarm.Log.Suppressed = srWasSuppressed;
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.UseRoot(srRealRoot);

		TestTemp.Gone(srRoot);   // tried again while a late write lets go (slow Macs)
	}
}

internal static void Block246() {
	// From one account's Steam chat, 'booster plan' is that account's plan - it named every account's gems and badges.
	var chatMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
	Check("Steam chat: 'booster plan' and 'booster plan all' are this account's - its name goes in front",
		(Commands.ThisBotFilledIn(chatMgr, "booster plan", "robo") == "booster robo plan")
		&& (Commands.ThisBotFilledIn(chatMgr, "booster plan all", "robo") == "booster robo plan all"),
		Commands.ThisBotFilledIn(chatMgr, "booster plan", "robo"));
	Check("Steam chat: 'pause 30m' and 'pause 2h' pause this account, not an account called '30m'",
		(Commands.ThisBotFilledIn(chatMgr, "pause 30m", "robo") == "pause robo 30m") && (Commands.ThisBotFilledIn(chatMgr, "pause 2h", "robo") == "pause robo 2h"),
		Commands.ThisBotFilledIn(chatMgr, "pause 30m", "robo"));
}

// ── 1.8.1: how the settings page reads ──
internal static void Block247() {
	string lkSrc = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string LkSrc(string rel) => File.ReadAllText(Path.Combine(lkSrc, rel)).Replace("\r\n", "\n");
	List<GamerFarm.Config.SettingDef> lkAll = [.. GamerFarm.Config.Settings.Global, .. GamerFarm.Config.Settings.Bot];
	GamerFarm.Config.SettingDef LkDef(string n) => GamerFarm.Config.Settings.FindBot(n) ?? GamerFarm.Config.Settings.FindGlobal(n)!;

	// Every setting of the 1.8.0 sections sits in a small titled box, and the boxes' order names only boxes that exist.
	string[] lkBoxed = [GamerFarm.Config.Settings.SecSpare, GamerFarm.Config.Settings.SecPoints, GamerFarm.Config.Settings.SecScamWatch,
		GamerFarm.Config.Settings.SecHealth, GamerFarm.Config.Settings.SecSaleEvents, GamerFarm.Config.Settings.SecPacks];
	List<string> lkNoBox = [.. GamerFarm.Config.Settings.Bot.Where(d => lkBoxed.Contains(d.Part ?? d.Section))
		.Concat(GamerFarm.Config.Settings.Global.Where(static d => d.Section == GamerFarm.Config.Settings.SecBackups))
		.Where(static d => string.IsNullOrEmpty(d.Group)).Select(static d => d.Name)];
	Check("settings page: every spare items, booster packs, Steam Points, scam watch, health, sale events and backups setting is in a titled box", lkNoBox.Count == 0, string.Join(", ", lkNoBox));
	List<string> lkOrphanOrder = [.. GamerFarm.Config.Settings.GroupOrder.SelectMany(kv => kv.Value.Where(g => !lkAll.Any(d => ((d.Part ?? d.Section) == kv.Key) && ((d.Group ?? "") == g))).Select(g => kv.Key + "/" + g))];
	lkOrphanOrder.RemoveAll(static o => !OperatingSystem.IsWindows() && (o == "Notifications/Pop-ups"));   // pop-ups are Windows only: off Windows that box has nothing in it
	Check("settings page: the box order names only boxes its section has", lkOrphanOrder.Count == 0, string.Join(", ", lkOrphanOrder));
	Check("settings page: spare items' boxes are What it does, What counts as spare, Never touch, Limits, Selling, Gems",
		string.Join("|", GamerFarm.Config.Settings.GroupOrder[GamerFarm.Config.Settings.SecSpare]) == "What it does|What counts as spare|Never touch|Limits|Selling|Gems");

	// With a switch off its settings hide: every spare-items setting but the switch shows only under it, directly or through
	// another one that does ("Send the sacks to" under "Gems afterwards" under the switch).
	bool LkUnder(GamerFarm.Config.SettingDef d, string owner, int depth = 0) {
		if (d.ShowWhen is not { } w || (depth > 6)) {
			return false;
		}

		string named = w[..w.IndexOf('=')].TrimEnd('!');

		return named == owner || LkUnder(LkDef(named), owner, depth + 1);
	}

	List<string> lkLoose = [.. GamerFarm.Config.Settings.Bot.Where(d => (d.Part == GamerFarm.Config.Settings.SecSpare) && (d.Name != "SpareItems") && !LkUnder(d, "SpareItems")).Select(static d => d.Name)];
	Check("settings page: with \"Deal with spare items\" off, every other spare-items setting is hidden", lkLoose.Count == 0, string.Join(", ", lkLoose));
	Check("settings page: the Steam Points, scam watch, health and sale events settings hide under their switch",
		GamerFarm.Config.Settings.Bot.Where(d => (d.Part == GamerFarm.Config.Settings.SecPoints) && (d.Name != "SpendPoints")).All(d => LkUnder(d, "SpendPoints"))
		&& GamerFarm.Config.Settings.Bot.Where(d => (d.Part == GamerFarm.Config.Settings.SecScamWatch) && (d.Name != "WatchForScams")).All(d => LkUnder(d, "WatchForScams"))
		&& GamerFarm.Config.Settings.Bot.Where(d => (d.Part == GamerFarm.Config.Settings.SecHealth) && (d.Name != "WatchHealth")).All(d => LkUnder(d, "WatchHealth"))
		&& GamerFarm.Config.Settings.Bot.Where(d => (d.Part == GamerFarm.Config.Settings.SecSaleEvents) && (d.Name != "SaleEvents")).All(d => LkUnder(d, "SaleEvents")));
	Check("settings page: \"Which game to nominate\" shows only while nominating, and \"Send the sacks to\" only while it sends them",
		(LkDef("SaleNominatePick").ShowWhen == "SaleAwardsNominate=true") && (LkDef("SpareGemsSendTo").ShowWhen == "SpareGems=3") && LkUnder(LkDef("SpareGemsSendTo"), "SpareItems"));

	// The page: boxes with titles, indented settings, a line under a switch that's off, a chain of ShowWhen followed.
	string lkJs = LkSrc("wwwroot/app.js");
	string lkCss = LkSrc("wwwroot/style.css");
	Check("settings page: the sections are drawn as titled boxes, with the dependent settings indented",
		lkJs.Contains("function groupedFields(section, fields, values, defaults)", StringComparison.Ordinal) && lkJs.Contains("<div class=\"sgtitle\">", StringComparison.Ordinal)
		&& lkJs.Contains("fieldHtml(d, values, defaults, depth(d))", StringComparison.Ordinal) && lkCss.Contains(".field.sub {", StringComparison.Ordinal) && lkCss.Contains(".sgroup {", StringComparison.Ordinal));
	Check("settings page: a switch that's off says in one line what turning it on does",
		lkJs.Contains("function offHint(def, values)", StringComparison.Ordinal) && lkJs.Contains("t('Its settings show here once it is on.')", StringComparison.Ordinal));
	Check("settings page: a setting under one that is itself hidden hides too",
		lkJs.Contains("return !owner || owner === def || depth > 8 || shownWhen(owner, values, depth + 1);", StringComparison.Ordinal));
	Check("settings page: long choices are a list, short ones side by side", lkJs.Contains("pills${stack ? ' stack' : ''}", StringComparison.Ordinal)
		&& lkCss.Contains(".pills.stack { flex-direction: column;", StringComparison.Ordinal));
	Check("settings page: the box order comes from the server", LkSrc("Web/WebHost.cs").Contains("GroupOrder = Settings.GroupOrder,", StringComparison.Ordinal));
	string lkSchema = System.Text.Json.JsonSerializer.Serialize(LkDef("SpareSellPrice"));
	Check("settings page: a setting's box is sent with it", lkSchema.Contains("\"Group\":\"Selling\"", StringComparison.Ordinal), lkSchema);

	// Every box title in every language.
	List<string> lkUntitled = [];

	foreach (string lang in new[] { "de", "es", "fr", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-CN" }) {
		using System.Text.Json.JsonDocument pack = System.Text.Json.JsonDocument.Parse(LkSrc($"wwwroot/lang/{lang}.json"));
		System.Text.Json.JsonElement ui = pack.RootElement.GetProperty("ui");
		lkUntitled.AddRange(lkAll.Select(static d => d.Group).OfType<string>().Distinct().Where(g => !ui.TryGetProperty(g, out _)).Select(g => $"{lang}:{g}"));
	}

	Check("settings page: every box title is translated in every language", lkUntitled.Count == 0, string.Join(", ", lkUntitled));

	// The (i) texts: each 1.8.0 setting says what it does, with an example, and every language has the new text (its numbers).
	string[] lk180 = ["SendScamWarnings", "ScamWatchTrustedDevices", "SendHealthAlerts", "ShareFarmTotals",
		"BackupAuto", "BackupFolder", "BackupPassword", "BackupKeep", "BackupHour", "BackupJitterMinutes", "BackupIncludeSettings", "BackupIncludeAccounts", "BackupIncludeAuthenticators",
		"BackupIncludeHistory", "BackupIncludeLogs", "BackupMessages", "BackupLocalCopy", "BackupRetryMinutes", "PhoneInstallHint", "IncludeFamilyLibrary", "YieldToFamily", "BorrowFamilyCopy",
		"FamilyWaitMinutes", "SaleEvents", "SaleEventsHumanToo", "SaleAwardsNominate", "SaleAwardsVote", "ClaimEventItems", "DiscoveryQueue", "SaleQuests", "SaleNextFest", "SaleNominatePick",
		"SaleGapMinSeconds", "SaleGapMaxSeconds", "SaleHumanGapMinMinutes", "SaleHumanGapMaxMinutes", "SaleCheckHours", "SpendPoints", "PointsKeepAtLeast", "PointsWeeklyCap",
		"PointsBuySeasonalBadge", "PointsBuyOlderBadges", "PointsBadgeMaxLevel", "PointsCheckEveryHours", "WatchForScams", "ScamWatchStopTrades", "ScamWatchCancelOffers", "ScamWatchRevokeKey",
		"ScamWatchApiKey", "ScamWatchDevices", "ScamWatchDetails", "ScamWatchSessions", "ScamWatchMinMinutes", "ScamWatchMaxMinutes", "WatchHealth", "HealthAlertBans", "HealthAlertTradeHold",
		"HealthAlertMarket", "HealthAlertLimited", "HealthAlertGuard", "HealthAlertPhone", "HealthMinHours", "HealthMaxHours", "SpareItems", "SpareAction", "SpareGems", "SpareGemsSendTo",
		"SpareKeepGems", "SpareMaxedBadgeCards", "SpareExtraCards", "SpareKeepCopies", "SpareFoils", "SpareBackgrounds", "SpareEmoticons",
		"SpareMaxPrice", "SpareNewDays", "SpareKeepItems", "SpareKeepGames", "SpareGemMarginPct", "SparePerRun", "SpareDailyItems", "SpareDailyValue", "SpareRunHours", "SpareGapSeconds",
		"SparePriceMaxAgeHours", "SpareSellPrice", "SpareDumpPct", "SpareRelistDays", "OpenBoosterPacks", "BoosterOpenNewDays", "BoosterNeverOpen", "BoosterUnopened", "BoosterSendTo", "BoosterCheckHours",
		// and the ones 1.8.1 added
		"BoosterMake", "BoosterPackGames", "BoosterKeepGems", "SpareRelistFloorPct", "SpareMinSale", "SpareDeclinedDays", "SpareHumanGapMinMinutes",
		"SpareHumanGapMaxMinutes", "SpareHumanPerLook"];
	string[] lkWindowsOnly = ["NotifyScam", "NotifyHealth"];
	List<string> lkNoExample = [.. lk180.Where(n => GamerFarm.Config.Settings.Find(n) is { } d && !(d.Tooltip.Contains("for example", StringComparison.OrdinalIgnoreCase) || d.Tooltip.Contains("e.g.", StringComparison.Ordinal)))];
	Check("tooltips: every 1.8.0 setting's (i) gives a real example", lkNoExample.Count == 0, string.Join(", ", lkNoExample));
	Check("tooltips: the selling price shows each choice on one example",
		LkDef("SpareSellPrice").Tooltip.Contains("a cent under the real price lists at 0.29, the same as the cheapest at 0.10, the median at 0.30.", StringComparison.Ordinal)
		&& LkDef("SpareSellPrice").Tooltip.Contains("(the 0.10 above: it lists at 0.29)", StringComparison.Ordinal));
	List<string> lkStale = [];

	foreach (string lang in new[] { "de", "es", "fr", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-CN" }) {
		using System.Text.Json.JsonDocument pack = System.Text.Json.JsonDocument.Parse(LkSrc($"wwwroot/lang/{lang}.json"));
		System.Text.Json.JsonElement settings = pack.RootElement.GetProperty("settings");

		foreach (string n in lk180.Concat(lkWindowsOnly)) {
			GamerFarm.Config.SettingDef? d = GamerFarm.Config.Settings.Find(n);
			string en = d?.Tooltip ?? "";

			if ((d == null) || !settings.TryGetProperty(n, out System.Text.Json.JsonElement s) || !s.TryGetProperty("tip", out System.Text.Json.JsonElement tip)) {
				continue;
			}

			// The example's numbers ("0.29", "41.5", "2,450" in any grouping) are in the translation too - an old text has none of them.
			string tr = tip.GetString()!.Replace(".", "", StringComparison.Ordinal).Replace(",", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
			List<string> nums = [.. System.Text.RegularExpressions.Regex.Matches(en, @"\d[\d.,]*\d|\d").Select(static m => m.Value.Replace(".", "", StringComparison.Ordinal).Replace(",", "", StringComparison.Ordinal)).Distinct()];

			if (nums.Any(x => !tr.Contains(x, StringComparison.Ordinal))) {
				lkStale.Add($"{lang}:{n}");
			}
		}
	}

	Check("tooltips: every language has the new explanations, with the examples' numbers", lkStale.Count == 0, string.Join(", ", lkStale.Take(30)));

	// The Turn-on pop-up: numbers from the server, drawn in the page's own words - no console text block.
	GamerFarm.Core.SpareItem LkItem(ulong id) => new(id, 440, GamerFarm.Core.SpareKind.Card, "440-c" + id, "card " + id, true, true);
	GamerFarm.Core.SparePlan lkPlan = new([
		new(LkItem(1), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("x"), 5, 120),
		new(LkItem(2), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("x"), 5, 100),
		new(LkItem(3), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("x"), 30, 0, 29, 25),
		new(LkItem(4), GamerFarm.Core.SpareVerdict.NotSpare, new GamerFarm.Core.Said("x")),
		new(LkItem(5), GamerFarm.Core.SpareVerdict.Keep, new GamerFarm.Core.Said("x")),
		new(LkItem(6), GamerFarm.Core.SpareVerdict.OverLimit, new GamerFarm.Core.Said("x"), 400),
		new(LkItem(7), GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("x")),
		new(LkItem(8), GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("x"))]);
	var lkCfg = new GamerFarm.Config.BotConfig { SparePerRun = 4, SpareDailyItems = 9, SpareNewDays = 0, BoosterUnopened = 1, BoosterSendTo = " main " };
	GamerFarm.Core.SwitchPreview.SpareNumbers lkN = GamerFarm.Core.SwitchPreview.Spare(lkPlan, lkCfg, 20, new GamerFarm.Core.MarketPrice(300, DateTime.UtcNow), true, "");
	Check("turn-on pop-up: spare items comes as numbers - 2 to gems (220 gems, worth 0.66), 1 to sell (you get 0.25)",
		(lkN.GemItems == 2) && (lkN.Gems == 220) && lkN.GemsWorth.StartsWith("0.66", StringComparison.Ordinal) && (lkN.SellItems == 1) && lkN.SellGet.StartsWith("0.25", StringComparison.Ordinal)
		&& (lkN.PerRun == 4) && (lkN.DailyItems == 9) && (lkN.NewDays == 0) && (lkN.Packs == 1) && (lkN.PacksTo == "main")
		&& (lkN.Kind == "spare"), $"{lkN}");
	GamerFarm.Core.SwitchPreview.SpareNumbers lkOff = GamerFarm.Core.SwitchPreview.Spare(null, new GamerFarm.Config.BotConfig(), 0, null, false, "");
	Check("turn-on pop-up: signed out, it still has the limits and no figures", !lkOff.SignedIn && (lkOff.GemItems == 0) && (lkOff.Currency == "") && (lkOff.PerRun > 0) && (lkOff.MaxPrice.Length > 0));
	GamerFarm.Core.SwitchPreview.PointsNumbers lkP = GamerFarm.Core.SwitchPreview.Points(null, new GamerFarm.Config.BotConfig { PointsKeepAtLeast = 1000, PointsWeeklyCap = 3000, LegitMode = true }, false, "");
	Check("turn-on pop-up: Steam Points comes as numbers too", (lkP.Kind == "points") && (lkP.Keep == 1000) && (lkP.WeekCap == 3000) && lkP.OwnDayOnly && (lkP.Buys.Count == 0));
	string lkWeb = LkSrc("Web/WebHost.cs");
	Check("turn-on pop-up: the preview answers with the numbers beside the text", lkWeb.Contains("SwitchPreview.LookAsync(bot, which, ctx.RequestAborted)", StringComparison.Ordinal)
		&& lkWeb.Contains("return Results.Json(new { ok = true, text, data });", StringComparison.Ordinal));
	Check("turn-on pop-up: big numbers, the limits as a list, still-pricing said, no console block",
		lkJs.Contains("function sparePreviewHtml(d)", StringComparison.Ordinal) && lkJs.Contains("function pointsPreviewHtml(d)", StringComparison.Ordinal)
		&& lkJs.Contains("tf('Still pricing {0} items - try again in a few minutes.'", StringComparison.Ordinal) && lkJs.Contains("<ul class=\"limits\">", StringComparison.Ordinal)
		&& !lkJs.Contains("<pre class=\"switch-preview\"", StringComparison.Ordinal) && !lkCss.Contains(".switch-preview", StringComparison.Ordinal));

	// Words: no "within 0 day(s)".
	Check("words: the new-items rule reads naturally for 0, 1 and 7 days",
		(GamerFarm.Core.SpareRun.NewItems(0) == "new items aren't held back") && (GamerFarm.Core.SpareRun.NewItems(1) == "nothing that came in during the last day")
		&& (GamerFarm.Core.SpareRun.NewItems(7) == "nothing that came in during the last 7 days") && !LkSrc("Core/SpareRun.cs").Contains("day(s), never a card", StringComparison.Ordinal));

	// Mini mode and the dashboard's chips: how long a break or a night has left.
	DateTime lkNow = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
	Check("state time: a break says how long is left", GamerFarm.Core.StateTime.When("break", lkNow.AddMinutes(4.2), lkNow).ToEnglish() == "5m to go");
	Check("state time: a break that's over says any moment", GamerFarm.Core.StateTime.When("break", lkNow.AddSeconds(-5), lkNow).ToEnglish() == "any moment");
	string lkUp = GamerFarm.Core.StateTime.When("asleep", lkNow.AddHours(7), lkNow).ToEnglish();
	Check("state time: asleep says when it gets up, in this PC's time", lkUp == "up ~" + lkNow.AddHours(7).ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), lkUp);
	Check("state time: idling at night says it too, and nothing else does",
		GamerFarm.Core.StateTime.When("nightidle", lkNow.AddHours(2), lkNow).ToEnglish().StartsWith("up ~", StringComparison.Ordinal)
		&& GamerFarm.Core.StateTime.When("playing", lkNow.AddHours(2), lkNow).IsEmpty && GamerFarm.Core.StateTime.When("break", null, lkNow).IsEmpty);
	string lkMain = LkSrc("Windows/MainWindow.cs");
	Check("mini mode: a break or a night shows its time left, kept inside the row", lkMain.Contains("StateTime.Mini(bot, DateTime.UtcNow)", StringComparison.Ordinal)
		&& lkMain.Contains("Math.Max(0, room - whenW)", StringComparison.Ordinal));
	Check("dashboard: the state chips say a break's time left and when it gets up", lkJs.Contains("function stateText(b)", StringComparison.Ordinal)
		&& lkJs.Contains("${esc(stateText(b))}</span></td>", StringComparison.Ordinal) && lkWeb.Contains("Until = StateTime.Until(b),", StringComparison.Ordinal));
}

// ── 2.0.7: a big inventory priced through a pretend market that answers like Steam's new search (100 a page, its own JSON),
// a little slow per request: the look ends, every game's pages are read, it says how far it is as it goes, and it stops
// when told. Live, 2026-11-30: the first 'spare preview' on 2.0.6 took 14 minutes behind the market's queue with nothing
// in the log, and read as hung.
internal static async Task Block248Async() {
	string pgRealRoot = GamerFarm.Config.ConfigStore.Root;
	string pgRoot = Path.Combine(Path.GetTempPath(), "nf-bigprice-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(pgRoot, "config"));
	TimeSpan pgEvery = GamerFarm.Core.SpareRun.ProgressEvery;

	try {
		GamerFarm.Config.ConfigStore.UseRoot(pgRoot);
		DateTime pgNow = DateTime.UtcNow;
		var pgAsked = new List<string>();
		const int PgGames = 20, PgPerGame = 60, PgBigGame = 250;
		const uint PgBase = 999770;
		uint PgApp(int g) => PgBase + (uint) g;
		int PgCount(uint app) => app == PgApp(0) ? PgBigGame : PgPerGame;
		async Task<(string?, bool)> PgMarket(string path, CancellationToken ct) {
			await Task.Delay(5, ct);
			lock (pgAsked) pgAsked.Add(path);
			string q = Uri.UnescapeDataString(path);
			if (q.Contains("/market/search", StringComparison.Ordinal)) {
				uint app = uint.Parse(q[(q.IndexOf("category_Game=app_", StringComparison.Ordinal) + 18)..].Split('&')[0], System.Globalization.CultureInfo.InvariantCulture);
				int start = int.Parse(q[(q.IndexOf("&start=", StringComparison.Ordinal) + 7)..].Split('&')[0], System.Globalization.CultureInfo.InvariantCulture);
				int total = PgCount(app);
				var results = Enumerable.Range(start, Math.Max(0, Math.Min(100, total - start))).Select(n => new {
					strHash = $"{app}-Card{n}", cSellOrders = 9, strMinSellSubtotal = $"$0.{5 + (n % 7):00}", eCurrency = 1
				});
				string answer = System.Text.Json.JsonSerializer.Serialize(new { data = new { start, total_count = total, results } });
				return (GamerFarm.Core.MarketSearch.ToLegacy(answer), true);
			}
			return ("{\"success\":true,\"lowest_price\":\"$0.07\",\"volume\":\"16\",\"median_price\":\"$0.07\"}", true);
		}
		void PgFresh() {
			GamerFarm.Core.SparePrices.Reset();   // puts the real market back - the pretend one goes in again every time
			GamerFarm.Core.SparePrices.Get = PgMarket;
		}
		List<GamerFarm.Core.SpareItem> pgItems = [.. Enumerable.Range(0, PgGames).SelectMany(g => Enumerable.Range(0, PgCount(PgApp(g))).Select(n =>
			new GamerFarm.Core.SpareItem((ulong) (500000 + (g * 1000) + n), PgApp(g), GamerFarm.Core.SpareKind.Card, $"{PgApp(g)}-Card{n}", $"Card{n}", true, true, 1, 2, 0)))];
		var pgRules = new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 50, KeepCopies = 0 };
		var pgBadges = new GamerFarm.Core.SpareBadges(Enumerable.Range(0, PgGames).ToDictionary(PgApp, static _ => 5), []);
		GamerFarm.Core.SparePlan PgPlan() => GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
			Items = pgItems, Badges = pgBadges, Rules = pgRules, Received = _ => pgNow.AddDays(-30), Price = GamerFarm.Core.SpareRun.PriceFor(1, pgRules),
			Currency = 1, Sack = GamerFarm.Core.SparePrices.Sack(1), GemValue = _ => 40, Now = DateTime.UtcNow });
		List<string> PgProgress(long since) => [.. Log.Since(since).Where(static e => (e.Source == "pgtest") && (e.Level == "INFO")
			&& e.Text.StartsWith("pricing spare items · ", StringComparison.Ordinal)).Select(static e => e.Text)];

		PgFresh();
		GamerFarm.Core.SpareRun.ProgressEvery = TimeSpan.Zero;
		long pgSeq = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		var pgWatch = System.Diagnostics.Stopwatch.StartNew();
		var pgDone = await GamerFarm.Core.SpareRun.PriceAsync(PgPlan, pgItems, pgRules, 1, 20, false, true, new FakeSpareSteam(), CancellationToken.None, "pgtest")
			.WaitAsync(TimeSpan.FromSeconds(60));
		pgWatch.Stop();
		List<string> pgLines = PgProgress(pgSeq);
		int pgSearches = pgAsked.Count(static a => a.Contains("/market/search", StringComparison.Ordinal));
		Check("2.0.7 big inventory, new search: 1,390 items over 20 games - the look ends, each game read to its last page (19 one-page games + 3 pages), none left unpriced",
			(pgSearches == (PgGames - 1) + 3) && Enumerable.Range(0, PgGames).All(g => GamerFarm.Core.SparePrices.Cached(PgApp(g)) is { } c && (c.Items.Count == PgCount(PgApp(g))))
			&& (pgDone.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 0) && (pgWatch.Elapsed < TimeSpan.FromSeconds(30)),
			$"searches {pgSearches}, unpriced {pgDone.Count(GamerFarm.Core.SpareVerdict.Unpriced)}, {pgWatch.ElapsedMilliseconds} ms");
		static (int Done, int Of) PgNumbers(string line) {
			string[] w = line["pricing spare items · ".Length..].Split(' ');
			return (int.Parse(w[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(w[3], System.Globalization.CultureInfo.InvariantCulture));
		}
		List<(int Done, int Of)> pgSteps = [.. pgLines.Select(PgNumbers)];
		Check("2.0.7 big inventory: the look says how far it is as it goes - counting up, always short of the end, never the last one",
			(pgSteps.Count >= PgGames - 1) && pgSteps.Zip(pgSteps.Skip(1)).All(static p => p.Second.Done == p.First.Done + 1) && pgSteps.All(static p => p.Done < p.Of)
			&& (pgSteps[0].Done == 1), string.Join(" | ", pgLines.Take(4)) + $" ... ({pgLines.Count})");
		Check("2.0.7 big inventory: the progress line stacks in the log views like the other 'still' lines",
			GamerFarm.Core.LogStack.KindOf(new GamerFarm.Core.Said("pricing spare items · {0} of about {1} lookups done", 3, 20)) == GamerFarm.Core.LogStack.Heartbeat);

		// Not said at all without an account (the checks', the background's own callers), nor faster than once a minute live.
		PgFresh();
		pgAsked.Clear();
		pgSeq = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		await GamerFarm.Core.SpareRun.PriceAsync(PgPlan, pgItems, pgRules, 1, 20, false, true, new FakeSpareSteam(), CancellationToken.None);
		PgFresh();
		GamerFarm.Core.SpareRun.ProgressEvery = pgEvery;
		await GamerFarm.Core.SpareRun.PriceAsync(PgPlan, pgItems, pgRules, 1, 20, false, true, new FakeSpareSteam(), CancellationToken.None, "pgtest");
		Check("2.0.7 big inventory: no progress lines without an account, and a look under a minute says none",
			(PgProgress(pgSeq).Count == 0) && (pgEvery == TimeSpan.FromMinutes(1)) && (pgAsked.Count(static a => a.Contains("/market/search", StringComparison.Ordinal)) == 2 * 22),
			$"{PgProgress(pgSeq).Count} lines, {pgAsked.Count} asked");

		// Told to stop (the preview's limit), it stops: the market's queue and its pages are cancelled, not waited out.
		PgFresh();
		pgAsked.Clear();
		using (CancellationTokenSource pgStop = new(TimeSpan.FromMilliseconds(60))) {
			bool pgCancelled = false;
			var pgStopWatch = System.Diagnostics.Stopwatch.StartNew();
			try {
				await GamerFarm.Core.SpareRun.PriceAsync(PgPlan, pgItems, pgRules, 1, 20, false, true, new FakeSpareSteam(), pgStop.Token).WaitAsync(TimeSpan.FromSeconds(10));
			} catch (OperationCanceledException) {
				pgCancelled = true;
			}
			Check("2.0.7 big inventory: a look told to stop partway stops at once, before the rest of its lookups",
				pgCancelled && (pgStopWatch.Elapsed < TimeSpan.FromSeconds(5)) && (pgAsked.Count < 22), $"{pgCancelled} {pgStopWatch.ElapsedMilliseconds} ms, {pgAsked.Count} asked");
		}
	} finally {
		GamerFarm.Core.SpareRun.ProgressEvery = pgEvery;
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.WalletRate.Reset();
		GamerFarm.Config.ConfigStore.UseRoot(pgRealRoot);
		TestTemp.Gone(pgRoot);
	}
}

// ── 1.8.1: spare items say only what they do, every action logged, booster settings, points preview, wake chip, market pace ──
internal static async Task Block249Async() {
	string svSrc = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string SvSrc(string rel) => File.ReadAllText(Path.Combine(svSrc, rel)).Replace("\r\n", "\n");
	string svJs = SvSrc("wwwroot/app.js");
	string svRealRoot = GamerFarm.Config.ConfigStore.Root;
	string svRoot = Path.Combine(Path.GetTempPath(), "nf-spare-says-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(svRoot, "config"));
	bool svWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	var svLog = new List<(string Level, string Text)>();
	void SvHeard(GamerFarm.Log.Entry e) { lock (svLog) { svLog.Add((e.Level, e.Said.ToEnglish())); } }
	GamerFarm.Log.Written += SvHeard;

	try {
		GamerFarm.Config.ConfigStore.UseRoot(svRoot);
		DateTime svNow = DateTime.UtcNow;
		const uint SvG = 999970;
		GamerFarm.Core.SpareItem SvCard(ulong id, string name) => new(id, SvG, GamerFarm.Core.SpareKind.Card, $"{SvG}-{name}", name, true, true, 1, 2, 0);
		var svRules = new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 25, KeepCopies = 0 };
		GamerFarm.Core.SparePlan SvPlan(List<GamerFarm.Core.SpareItem> items, Func<GamerFarm.Core.SpareItem, GamerFarm.Core.MarketPrice?> price) => GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
			Items = items, Badges = new GamerFarm.Core.SpareBadges(new Dictionary<uint, int> { [SvG] = 5 }, []), Rules = svRules,
			Received = _ => svNow.AddDays(-30), Price = price, Sack = new GamerFarm.Core.MarketPrice(300, svNow, 300, 20), GemValue = _ => 40, Now = svNow });

		// Two cheap ones (gems), two dear ones over the limit, one with no price.
		var mixed = SvPlan([SvCard(1, "Cheap"), SvCard(2, "Cheap"), SvCard(3, "Heavy"), SvCard(4, "Heavy"), SvCard(5, "Nameless")],
			i => i.Name == "Nameless" ? null : new GamerFarm.Core.MarketPrice(i.Name == "Heavy" ? 80 : 10, svNow, i.Name == "Heavy" ? 80 : 10, 20));
		Check("spare: an item over the price limit still isn't touched", mixed.Actions.All(static d => d.Item.Name != "Heavy")
			&& mixed.Decisions.Where(static d => d.Item.Name == "Heavy").All(static d => d.Verdict == GamerFarm.Core.SpareVerdict.OverLimit));
		var svLook = new GamerFarm.Core.SpareRun.Look(mixed, 20, [], new HashSet<ulong>(), GamerFarm.Core.SpareLedger.Load("sv-preview"), svRules);
		string shown = GamerFarm.Core.SpareRun.Preview("sv-preview", svLook);
		Check("spare preview: only what it will do - no kept lines, no over-limit items, nothing left for you to decide",
			shown.Contains("to gems", StringComparison.Ordinal) && shown.Contains("Cheap", StringComparison.Ordinal) && !shown.Contains("Heavy", StringComparison.Ordinal)
			&& !shown.Contains("kept", StringComparison.Ordinal) && !shown.Contains("left for you", StringComparison.Ordinal) && !shown.Contains("over", StringComparison.Ordinal)
			&& !shown.Contains("needed for the badge", StringComparison.Ordinal) && !shown.Contains("a copy you keep", StringComparison.Ordinal)
			&& shown.Contains("today: 0 of", StringComparison.Ordinal), shown);
		var nothing = SvPlan([SvCard(6, "Heavy"), SvCard(7, "Heavy")], _ => new GamerFarm.Core.MarketPrice(80, svNow, 80, 20));
		string svNone = GamerFarm.Core.SpareRun.Preview("sv-none", new GamerFarm.Core.SpareRun.Look(nothing, 20, [], new HashSet<ulong>(), GamerFarm.Core.SpareLedger.Load("sv-none"), svRules));
		Check("spare preview: nothing to do is one line", svNone == "sv-none: nothing to turn into gems or sell right now", svNone);
		string pricingOnly = GamerFarm.Core.SpareRun.Preview("sv-none", new GamerFarm.Core.SpareRun.Look(nothing, 20, [], new HashSet<ulong>(), GamerFarm.Core.SpareLedger.Load("sv-none"), svRules, 12));
		Check("spare preview: nothing to do yet, still pricing - that one line and the progress", pricingOnly.StartsWith("sv-none: nothing to turn into gems or sell right now", StringComparison.Ordinal)
			&& pricingOnly.Contains("still pricing 12 item(s)", StringComparison.Ordinal) && !pricingOnly.Contains("kept", StringComparison.Ordinal), pricingOnly);
		lock (svLog) svLog.Clear();
		GamerFarm.Core.SpareRun.PostPreviewOnce("sv-preview", svLook);
		string posted;
		lock (svLog) posted = string.Join(" | ", svLog.Select(static l => l.Text));
		Check("spare preview: the first-look message says what it would do, nothing about items it leaves", posted.Contains("2 to gems", StringComparison.Ordinal)
			&& !posted.Contains("left for you", StringComparison.Ordinal) && !posted.Contains("decide", StringComparison.Ordinal), posted);
		Check("spare: over the limit, the reason is only for the debug log", !mixed.Decisions.Any(static d => d.Why.ToEnglish().Contains("left for you", StringComparison.Ordinal)));

		// The pop-up: what it will do, no "kept" figure, and how many happen per look and per day.
		var svNumbers = GamerFarm.Core.SwitchPreview.Spare(mixed, new GamerFarm.Config.BotConfig { SparePerRun = 1, SpareDailyItems = 9 }, 20, null, true, "");
		Check("turn-on pop-up: no kept or over-limit numbers", (typeof(GamerFarm.Core.SwitchPreview.SpareNumbers).GetProperty("Kept") == null)
			&& (typeof(GamerFarm.Core.SwitchPreview.SpareNumbers).GetProperty("Decide") == null) && (svNumbers.GemItems == 2) && (svNumbers.PerRun == 1) && (svNumbers.DailyItems == 9));
		Check("turn-on pop-up: says how many happen a look and a day, not just the totals",
			svJs.Contains("tf('Not all at once: the first {0} at its next look, then at most {1} a day', ", StringComparison.Ordinal)
			&& !svJs.Contains("over your price limit, left for you", StringComparison.Ordinal) && !svJs.Contains("bigNumber(d.Kept", StringComparison.Ordinal));
		Check("words: no \"left for you to decide\" anywhere a person reads it", Directory.GetFiles(Path.Combine(svSrc, "wwwroot", "lang"), "*.json").All(f => !File.ReadAllText(f).Contains("left for you to decide", StringComparison.Ordinal))
			&& !SvSrc("Core/SpareRun.cs").Contains("left for you to decide", StringComparison.Ordinal) && !SvSrc("Core/Seller.cs").Contains("left for you to decide", StringComparison.Ordinal)
			&& !SvSrc("Core/Spare.cs").Contains("left for you to decide", StringComparison.Ordinal));
		Check("right before listing: worth more than the limit now is only a debug line", GamerFarm.Core.Seller.OverLimit(new GamerFarm.Core.Said("worth {0} now - over your price limit, not listed", "0.80"))
			&& !GamerFarm.Core.Seller.OverLimit(new GamerFarm.Core.Said("no market price just now")));

		// ── every action is one clear line in the log
		var svLedger = GamerFarm.Core.SpareLedger.Load("sv-act");
		svLedger.Approved = true;
		var svSteam = new FakeSpareSteam();
		lock (svLog) svLog.Clear();
		var svDone = await GamerFarm.Core.SpareRun.ActAsync(mixed, svRules, svLedger, svSteam, "sv-act", static () => DateTime.Now, CancellationToken.None);
		List<(string Level, string Text)> acted;
		lock (svLog) acted = [.. svLog];
		Check("log: each item turned into gems is one line, saying what and how many gems", (svDone.GemItems == 2)
			&& acted.Count(static l => l.Level != "DEBUG" && l.Text.StartsWith("Cheap (", StringComparison.Ordinal) && l.Text.EndsWith(") → 40 gems", StringComparison.Ordinal)) == 2,
			string.Join(" | ", acted.Select(static l => $"{l.Level} {l.Text}")));
		var sellRules = new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 25, Action = 2, KeepCopies = 0 };
		var sellPlan = new GamerFarm.Core.SparePlan([new(SvCard(8, "Seller"), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("x"), 10, 0, 10, 8)]);
		lock (svLog) svLog.Clear();
		await GamerFarm.Core.SpareRun.ActAsync(sellPlan, sellRules, svLedger, svSteam, "sv-act", static () => DateTime.Now, CancellationToken.None);
		lock (svLog) acted = [.. svLog];
		Check("log: an item going to the market isn't said twice - the listing itself is the line (\"listed X (game) for ...\")",
			!acted.Any(static l => l.Level != "DEBUG" && l.Text.StartsWith("selling ", StringComparison.Ordinal))
			&& SvSrc("Core/Seller.cs").Contains("Log.Good(ListedSaid(offer, Money(offer.BuyerCents, bot), Money(offer.YouGetCents, bot)), bot.Name);", StringComparison.Ordinal),
			string.Join(" | ", acted.Select(static l => $"{l.Level} {l.Text}")));
		var packs = new List<GamerFarm.Core.Spare.PackDecision> { new(new(9, SvG, GamerFarm.Core.SpareKind.BoosterPack, $"{SvG}-Pack", "Sv Pack", true, true), false, new GamerFarm.Core.Said("x"), Disposable: true) };
		lock (svLog) svLog.Clear();
		await GamerFarm.Core.SpareRun.UnopenedAsync(packs, 1, "mainacct", svSteam, _ => null, svRules, svLedger, static () => DateTime.Now, CancellationToken.None, "sv-act");
		lock (svLog) acted = [.. svLog];
		Check("log: unopened packs sent to another account - one line", acted.Count(static l => l.Level != "DEBUG" && l.Text.StartsWith("unopened booster packs: sent 1", StringComparison.Ordinal)) == 1,
			string.Join(" | ", acted.Select(static l => $"{l.Level} {l.Text}")));
		Check("log: a listing stepped down says it was lowered, from and to",
			GamerFarm.Core.SpareListings.StepSaid("Scout", 7, 30, 29, 0).ToEnglish() == "lowered Scout from 0.30 to 0.29 - unsold 7 days",
			GamerFarm.Core.SpareListings.StepSaid("Scout", 7, 30, 29, 0).ToEnglish());
		var soldRec = new GamerFarm.Core.OurListings.Entry(11, $"{SvG}-Sold One", 26, svNow.AddDays(-2), Tracked: true, Active: true, BuyerCents: 30);
		var (_, soldDeclined, soldNow) = GamerFarm.Core.OurListings.JudgeAll([soldRec], [], true,
			new GamerFarm.Core.OurListings.History([new(11, $"{SvG}-Sold One", 26, svNow.AddHours(-3))], DateTime.MinValue), svNow);
		string soldLine = soldNow.Count == 1 ? GamerFarm.Core.SpareRun.SoldSaid(soldNow[0], 0).ToEnglish() : "";
		Check("log: a listing of ours that sold is told as sold, by name and price", (soldNow.Count == 1) && (soldDeclined.Count == 0)
			&& soldLine.StartsWith("sold Sold One (", StringComparison.Ordinal) && soldLine.EndsWith("for 0.30 · you got 0.26", StringComparison.Ordinal), soldLine);
		var (_, _, notSold) = GamerFarm.Core.OurListings.JudgeAll([soldRec], [], true, new GamerFarm.Core.OurListings.History([], DateTime.MinValue), svNow);
		Check("log: a listing that went without a sale isn't called sold", notSold.Count == 0);
		Check("log: a listing gone from the market makes the look read the market history, so a sale can be told",
			GamerFarm.Core.OurListings.Gone([soldRec], [], svNow) && !GamerFarm.Core.OurListings.Gone([soldRec], [new(1, 11, soldRec.Hash, 26, soldRec.At, false)], svNow));
		string spareRunSrc = SvSrc("Core/SpareRun.cs");
		Check("log: sold and declined listings are each logged as they're found", spareRunSrc.Contains("Say(soldNow.Count > EachOwnLine, SoldSaid(s, currency), bot.Name);", StringComparison.Ordinal)
			&& spareRunSrc.Contains("Log.Info(DeclinedSaid(d.Hash, rules.DeclinedDays), bot.Name);", StringComparison.Ordinal));
		Check("log: making a pack, opening one and crafting a badge each log a line",
			SvSrc("Modules/Boosters.cs").Contains("Log.Reward(MadeSaid(offer.Name, gems), Bot.Name);", StringComparison.Ordinal)
			&& SvSrc("Modules/Boosters.Auto.cs").Contains("Log.Reward(Boosters.MadeSaid(offer.Name, made.Gems), Bot.Name);", StringComparison.Ordinal)
			&& spareRunSrc.Contains("new Said(\"opened {0}: {1}\", PackSaid(pack), CardsSaid(pack, cards))", StringComparison.Ordinal)
			&& SvSrc("Modules/BadgeCraft.cs").Contains("Log.Reward(new Said(\"crafted {0} badge(s): {1} · +{2} XP\"", StringComparison.Ordinal)
			&& SvSrc("Core/Looting.cs").Contains("Log.Good(line, bot.Name);", StringComparison.Ordinal));

		// ── packs per look on a human-mode account
		Check("packs: a human-mode account opens \"Items per look, human mode\" a look, a robot all of them",
			(GamerFarm.Core.SpareRun.PacksPerLook(new GamerFarm.Config.BotConfig { LegitMode = true, SpareHumanPerLook = 2, SparePerRun = 7 }) == 2)
			&& (GamerFarm.Core.SpareRun.PacksPerLook(new GamerFarm.Config.BotConfig { SpareHumanPerLook = 2, SparePerRun = 7 }) == 50));

		// ── the market in another currency: decided from the dollar search pages at a learned rate, a handful of requests
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.WalletRate.Reset();
		const int Cad = 20;
		var asked = new List<string>();
		int UsdOf(string name) => 5 + (int.Parse(name.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture) % 12);
		int CadOf(int usd) => (int) Math.Round(usd * 1.4, MidpointRounding.AwayFromZero);
		GamerFarm.Core.SparePrices.Get = (path, _) => {
			lock (asked) asked.Add(path);
			string q = Uri.UnescapeDataString(path);
			if (q.Contains("/market/search", StringComparison.Ordinal)) {
				uint app = uint.Parse(q[(q.IndexOf("category_Game=app_", StringComparison.Ordinal) + 18)..].Split('&')[0], System.Globalization.CultureInfo.InvariantCulture);
				var rows = Enumerable.Range(0, 12).Select(n => new { hash_name = $"{app}-Card{n}", sell_listings = 20, sell_price = UsdOf($"Card{n}") });
				return Task.FromResult<(string?, bool)>((System.Text.Json.JsonSerializer.Serialize(new { success = true, start = 0, pagesize = 100, total_count = 12, results = rows }), true));
			}
			string hash = q[(q.IndexOf("market_hash_name=", StringComparison.Ordinal) + 17)..];
			int cad = hash.Contains("Sack", StringComparison.Ordinal) ? 420 : CadOf(UsdOf(hash[(hash.IndexOf('-') + 1)..]));
			string money = $"CDN$ {cad / 100}.{cad % 100:00}";
			return Task.FromResult<(string?, bool)>(($"{{\"success\":true,\"lowest_price\":\"{money}\",\"volume\":\"16\",\"median_price\":\"{money}\"}}", true));
		};
		List<GamerFarm.Core.SpareItem> big = [.. Enumerable.Range(0, 720).Select(n => {
			uint game = SvG + 1 + (uint) (n / 240);
			string name = $"Card{n % 12}";
			return new GamerFarm.Core.SpareItem((ulong) (100000 + n), game, GamerFarm.Core.SpareKind.Card, $"{game}-{name}", name, true, true, 1, 2, 0);
		})];
		var bigRules = new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 50, KeepCopies = 0 };
		var bigBadges = new GamerFarm.Core.SpareBadges(new Dictionary<uint, int> { [SvG + 1] = 5, [SvG + 2] = 5, [SvG + 3] = 5 }, []);
		GamerFarm.Core.SparePlan BigPlan() => GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
			Items = big, Badges = bigBadges, Rules = bigRules, Received = _ => svNow.AddDays(-30), Price = GamerFarm.Core.SpareRun.PriceFor(Cad, bigRules),
			Currency = Cad, Sack = GamerFarm.Core.SparePrices.Sack(Cad), GemValue = _ => 40, Now = DateTime.UtcNow });
		var bigPlan = await GamerFarm.Core.SpareRun.PriceAsync(BigPlan, big, bigRules, Cad, 60, false, true, new FakeSpareSteam(), CancellationToken.None);
		int searches = asked.Count(static a => a.Contains("/market/search", StringComparison.Ordinal));
		int singles = asked.Count(static a => a.Contains("/market/priceoverview/", StringComparison.Ordinal) && !a.Contains("Sack", StringComparison.Ordinal));
		Check("market in Canadian dollars: 720 spare items decided from 3 search pages and a few single lookups for the rate - not 720 lookups",
			(searches == 3) && (singles <= GamerFarm.Core.WalletRate.SamplesNeeded + 1) && (bigPlan.Count(GamerFarm.Core.SpareVerdict.Gems) + bigPlan.Count(GamerFarm.Core.SpareVerdict.Sell) == 720)
			&& (GamerFarm.Core.SpareRun.StillToPrice(bigPlan, Cad, bigRules) == 0),
			$"searches {searches}, singles {singles}, gems {bigPlan.Count(GamerFarm.Core.SpareVerdict.Gems)}, sell {bigPlan.Count(GamerFarm.Core.SpareVerdict.Sell)}, unpriced {bigPlan.Count(GamerFarm.Core.SpareVerdict.Unpriced)}");
		double? learned = GamerFarm.Core.WalletRate.Learned(Cad, DateTime.UtcNow);
		GamerFarm.Core.WalletRate.Flush();   // 2.1.1: the way out writes what the round of saves hadn't yet
		GamerFarm.Core.WalletRate.Reset();   // as after a restart
		Check("market in Canadian dollars: the rate is learned from items priced both ways (about 1.40), kept over a restart, and asked again after a day",
			(learned is double l1) && (Math.Abs(l1 - 1.4) < 0.05) && (GamerFarm.Core.WalletRate.Learned(Cad, DateTime.UtcNow) == learned)
			&& !GamerFarm.Core.WalletRate.NeedsSamples(Cad, DateTime.UtcNow) && GamerFarm.Core.WalletRate.NeedsSamples(Cad, DateTime.UtcNow.AddHours(25))
			&& !GamerFarm.Core.WalletRate.NeedsSamples(1, DateTime.UtcNow), $"{learned}");

		Check("market in Canadian dollars: the rate is the median - one odd item doesn't move it", GamerFarm.Core.WalletRate.Learned(Cad, DateTime.UtcNow) is double
			&& (new Func<bool>(() => {
				GamerFarm.Core.WalletRate.Observe(77, "1-a", 10, 14, DateTime.UtcNow);
				GamerFarm.Core.WalletRate.Observe(77, "1-b", 10, 99, DateTime.UtcNow);
				GamerFarm.Core.WalletRate.Observe(77, "1-c", 10, 13, DateTime.UtcNow);
				return Math.Abs(GamerFarm.Core.WalletRate.Learned(77, DateTime.UtcNow)!.Value - 1.4) < 0.001;
			}))() && (GamerFarm.Core.WalletRate.Table(Cad) is > 1 and < 2) && (GamerFarm.Core.WalletRate.ForDeciding(78) == null));
		Check("market in Canadian dollars: near the price limit a converted price isn't trusted - that item is asked in its own currency",
			GamerFarm.Core.SparePrices.Borderline(45, 50) && GamerFarm.Core.SparePrices.Borderline(60, 50) && !GamerFarm.Core.SparePrices.Borderline(30, 50) && !GamerFarm.Core.SparePrices.Borderline(70, 50));
		asked.Clear();
		var estimated = new GamerFarm.Core.Seller.Offer(100001, "Game", "Card1", 8, 8, 6, $"{SvG + 1}-Card1");
		var (realOffer, _) = await GamerFarm.Core.Seller.RepriceAsync(estimated with { BuyerCents = 99, YouGetCents = 86 }, Cad, 0, 50, null, null, CancellationToken.None);
		Check("market in Canadian dollars: a listing is always priced from its real Canadian price right before it goes up, never the converted one",
			(realOffer?.BuyerCents == CadOf(UsdOf("Card1")) - 1) && asked.Count(static a => a.Contains("/market/priceoverview/", StringComparison.Ordinal) && a.Contains("currency=20&", StringComparison.Ordinal)) == 1,
			$"{realOffer?.BuyerCents} {string.Join(" ", asked)}");
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.WalletRate.Reset();
	} finally {
		GamerFarm.Log.Written -= SvHeard;
		GamerFarm.Log.Suppressed = svWasSuppressed;
		GamerFarm.Config.ConfigStore.UseRoot(svRealRoot);
		try { Directory.Delete(svRoot, true); } catch (IOException) { }
	}

	// ── the market's pace: an hourly cap on top of the gap
	{
		const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
		Type pb = typeof(GamerFarm.PriceBook);
		FieldInfo httpF = pb.GetField("Http", All)!, httpBF = pb.GetField("HttpB", All)!;
		object httpBefore = httpF.GetValue(null)!, httpBBefore = httpBF.GetValue(null)!;
		PropertyInfo gapP = pb.GetProperty("GapForTests", All)!, capP = pb.GetProperty("HourCapForTests", All)!;
		FieldInfo coolUntilF = pb.GetField("_coolUntil", All)!;
		MethodInfo forgetSent = pb.GetMethod("ForgetSent", All)!;
		object? gapBefore = gapP.GetValue(null);
		string capRoot = Path.Combine(Path.GetTempPath(), "nf-hour-cap-" + Guid.NewGuid().ToString("N"));
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		var fake = new FakePing((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"success\":true,\"lowest_price\":\"$0.10\"}") }));

		try {
			GamerFarm.Config.ConfigStore.UseRoot(capRoot);
			httpF.SetValue(null, new HttpClient(fake));
			httpBF.SetValue(null, new HttpClient(fake));
			gapP.SetValue(null, 0.001);
			capP.SetValue(null, 3);
			coolUntilF.SetValue(null, DateTime.MinValue);
			forgetSent.Invoke(null, null);
			List<bool> asked = [];
			for (int i = 0; i < 4; i++) {
				asked.Add((await GamerFarm.PriceBook.MarketGetAsync($"/market/priceoverview/?appid=753&currency=20&market_hash_name=cap{i}", CancellationToken.None)).Asked);
			}
			Check("market pace: no more lookups in an hour than the cap - the next waits, nothing sent", asked.SequenceEqual([true, true, true, false]) && (fake.Calls == 3),
				string.Join(",", asked) + $" calls {fake.Calls}");
			capP.SetValue(null, null);
			Check("market pace: the default is 360 lookups an hour (the 10-second gap's own pace) - the cap is a backstop",
				GamerFarm.PriceBook.DefaultHourCap == 360);
			Check("market pace: the time left counts the cap - 720 lookups at a 10-second gap is about 4 hours, not 2",
				(GamerFarm.PriceBook.EtaSeconds(720, 10, 180) == (180 * 10) + (540 * 20)) && (GamerFarm.PriceBook.EtaSeconds(14, 8, 180) == 112),
				$"{GamerFarm.PriceBook.EtaSeconds(720, 10, 180)}");
		} finally {
			capP.SetValue(null, null);
			gapP.SetValue(null, gapBefore);
			httpF.SetValue(null, httpBefore);
			httpBF.SetValue(null, httpBBefore);
			coolUntilF.SetValue(null, DateTime.MinValue);
			forgetSent.Invoke(null, null);
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			try { Directory.Delete(capRoot, true); } catch (IOException) { }
		}
	}

	// ── booster settings that have an effect stay in sight
	Check("booster packs: \"Leave new packs alone\", \"Never open packs from these games\" and \"Packs it doesn't open\" always show",
		(GamerFarm.Config.Settings.FindBot("BoosterNeverOpen")!.ShowWhen == null) && (GamerFarm.Config.Settings.FindBot("BoosterOpenNewDays")!.ShowWhen == null)
		&& (GamerFarm.Config.Settings.FindBot("BoosterUnopened")!.ShowWhen == null));

	// ── a game name with an ampersand on the booster page
	{
		Type svBoost = typeof(Rng).Assembly.GetType("GamerFarm.Modules.Boosters")!;
		object? svPage = svBoost.GetMethod("ParsePage", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null,
			["<script>CBoosterCreatorPage.Init([{\"appid\":590830,\"name\":\"s&amp;box\",\"series\":1,\"price\":\"400\",\"unavailable\":false}], parseFloat(\"1\"), parseFloat(\"1\"), parseFloat(\"0\"));</script>"]);
		var svOffers = svPage == null ? null : (IDictionary) svPage.GetType().GetProperty("Offers")!.GetValue(svPage)!;
		string? svName = svOffers?[590830u] is { } o ? (string?) o.GetType().GetProperty("Name")!.GetValue(o) : null;
		Check("booster page: \"s&amp;box\" reads as s&box", svName == "s&box", svName ?? "null");
	}

	// ── the Steam Points pop-up says what it would really buy
	var svPoints = GamerFarm.Core.SwitchPreview.Points(null, new GamerFarm.Config.BotConfig { PointsBuySeasonalBadge = true, PointsBuyOlderBadges = true, PointsBadgeMaxLevel = 10 }, false, "");
	Check("points pop-up: carries the badge switches and the top level", svPoints.Seasonal && svPoints.Older && (svPoints.MaxLevel == 10));
	Check("points pop-up: worded from the switches, not always \"only the seasonal badge\"",
		!svJs.Contains("Only levels of the seasonal badge - about 100 XP", StringComparison.Ordinal)
		&& svJs.Contains("d.Seasonal && d.Older", StringComparison.Ordinal)
		&& svJs.Contains("tf('Levels of the seasonal badge, then older seasonal badges, up to level {0} each - about 100 XP for every 1,000 points', d.MaxLevel)", StringComparison.Ordinal));

	// ── asleep a moment past its wake time
	DateTime svT = new(2026, 10, 13, 9, 0, 0, DateTimeKind.Local);
	Check("state time: asleep just past its wake time says any moment, not tomorrow",
		(GamerFarm.Modules.HumanMode.WakeDue(svT.AddMinutes(-3), svT.AddHours(14), 537, svT) == svT.AddMinutes(-3))
		&& (GamerFarm.Core.StateTime.When("asleep", DateTime.UtcNow.AddMinutes(-3), DateTime.UtcNow).ToEnglish() == "any moment"));
	Check("state time: after bedtime it still says tomorrow's wake", GamerFarm.Modules.HumanMode.WakeDue(svT.AddHours(-1), svT.AddMinutes(-5), 480, svT) == svT.Date.AddDays(1).AddMinutes(480));
}

// ── 1.8.1: selling spread through the day ──
internal static async Task Block250Async() {
	string spSrcDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
	string SpSrc(string rel) => File.ReadAllText(Path.Combine(spSrcDir, rel)).Replace("\r\n", "\n");
	DateTime spNow = new(2026, 10, 13, 14, 0, 0, DateTimeKind.Local);

	// ── how many a look: what's left today over the looks left in its day, never past the per-look number
	var sp6h = GamerFarm.Core.SpareSpread.For(50, 0, 25, 1, spNow, spNow, spNow.AddHours(6));
	Check("spread: 50 a day over a 6-hour day, a look every hour - about 9 a look, an hour apart",
		(sp6h is { PerLook: 9, LooksLeft: 6 }) && (sp6h.Spacing == TimeSpan.FromHours(1)), $"{sp6h}");
	var spLate = GamerFarm.Core.SpareSpread.For(50, 20, 25, 1, spNow, spNow.AddHours(-3), spNow.AddHours(3));
	Check("spread: 30 left with 3 hours of its day to go - 10 a look", spLate is { PerLook: 10, LooksLeft: 3 }, $"{spLate}");
	var spCapped = GamerFarm.Core.SpareSpread.For(10, 0, 3, 12, spNow, spNow, spNow.AddHours(14));
	Check("spread: the per-look number caps it - 10 a day at most 3 a look in a 14-hour day: 3 a look, looks spread about 3.5 hours apart",
		(spCapped is { PerLook: 3 }) && (spCapped.Spacing == TimeSpan.FromHours(3.5)), $"{spCapped}");
	var spMidnight = GamerFarm.Core.SpareSpread.For(50, 0, 25, 1, spNow, spNow.AddHours(-6), spNow.AddHours(1));
	Check("spread: a new calendar day an hour before bed doesn't do the whole day in one look - at most twice its even share",
		spMidnight is { PerLook: 16 }, $"{spMidnight}");
	Check("spread: no day in force (its day is over) - nothing to spread over", GamerFarm.Core.SpareSpread.For(50, 0, 25, 1, spNow, spNow.AddHours(-8), spNow.AddMinutes(-1)) == null);

	// ── the gaps between items fill the look, inside the gaps set
	var (spLo, spHi) = GamerFarm.Core.SpareSpread.Gap(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(12), sp6h!);
	Check("spread: 9 items an hour with gaps of 3 to 12 minutes - each gap about 6-7 minutes, so the items spread over the hour",
		(spLo >= TimeSpan.FromMinutes(3)) && (spHi <= TimeSpan.FromMinutes(12)) && (spLo <= TimeSpan.FromMinutes(6.7)) && (spHi >= TimeSpan.FromMinutes(6.6))
		&& (spHi - spLo < TimeSpan.FromMinutes(7)) && (TimeSpan.FromTicks(spHi.Ticks * 8) <= TimeSpan.FromMinutes(80)), $"{spLo} - {spHi}");
	var (spLo2, spHi2) = GamerFarm.Core.SpareSpread.Gap(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(8), spCapped!);
	Check("spread: never outside the gaps set", (spLo2 >= TimeSpan.FromMinutes(2)) && (spHi2 <= TimeSpan.FromMinutes(8)) && (spLo2 <= spHi2), $"{spLo2} - {spHi2}");

	// ── robot accounts stay as they are
	var spRobot = new GamerFarm.Core.Bot("sp-robot", new GamerFarm.Config.BotConfig { SpareDailyItems = 50, SpareHumanPerLook = 25, SparePerRun = 7 });
	var spHumanNoDay = new GamerFarm.Core.Bot("sp-human", new GamerFarm.Config.BotConfig { LegitMode = true, SpareDailyItems = 50, SpareHumanPerLook = 25 });
	Check("spread: a robot account isn't spread - its own \"Items at a time\"",
		GamerFarm.Core.SpareSpread.Of(spRobot, new GamerFarm.Core.SpareLedger(), GamerFarm.Core.SpareRules.From(spRobot.Cfg)) == null
		&& (GamerFarm.Core.SpareRules.From(spRobot.Cfg).PerRun == 7));
	Check("spread: a human-mode account with no day worked out yet keeps \"Items per look, human mode\"",
		GamerFarm.Core.SpareSpread.Of(spHumanNoDay, new GamerFarm.Core.SpareLedger(), GamerFarm.Core.SpareRules.From(spHumanNoDay.Cfg)) == null);

	// ── said plainly in the preview
	var spPlan = new GamerFarm.Core.SparePlan([new(new GamerFarm.Core.SpareItem(1, 999950, GamerFarm.Core.SpareKind.Card, "999950-One", "One", true, true, 1, 2, 0),
		GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("x"))]);
	var spShown = sp6h! with { NextLookUtc = DateTime.UtcNow.AddMinutes(20), Ends = DateTime.Now.AddHours(6) };
	string spPreview = GamerFarm.Core.SpareRun.Preview("sp-new", new GamerFarm.Core.SpareRun.Look(spPlan, 20, [], new HashSet<ulong>(), new GamerFarm.Core.SpareLedger(),
		new GamerFarm.Core.SpareRules { On = true, PerRun = 9 }, 0, spShown));
	Check("spread: the preview says it - \"spread over its day: about 9 a look, next look ~14:20\"",
		spPreview.Contains("spread over its day: about 9 a look, next look ~", StringComparison.Ordinal), spPreview);
	string spLast = GamerFarm.Core.SpareSpread.Said(sp6h with { NextLookUtc = DateTime.UtcNow.AddHours(2), Ends = DateTime.Now.AddHours(1) }).ToEnglish();
	Check("spread: the last look of its day says so", spLast == "spread over its day: about 9 a look - its last look today", spLast);

	// ── the module: a look only does items when the spread says it's time, then the next look an hour or so later
	string spModule = SpSrc("Modules/SpareItems.cs");
	Check("spread: the background look acts only once the spread's time between looks has gone by - a pricing look in between only prices",
		spModule.Contains("bool acted = !Bot.Cfg.LegitMode || (DateTime.UtcNow >= _actAt);", StringComparison.Ordinal)
		&& spModule.Contains("act: acted,", StringComparison.Ordinal)
		&& spModule.Contains("ran?.Spacing is TimeSpan spacing", StringComparison.Ordinal));
	string spSteam = SpSrc("Core/SpareSteam.cs");
	Check("spread: the gaps between items on a human-mode account follow the spread", spSteam.Contains("SpareSpread.Gap(", StringComparison.Ordinal));

	// ── the settings say it spreads
	string spPerLookTip = GamerFarm.Config.Settings.FindBot("SpareHumanPerLook")!.Tooltip, spDailyTip = GamerFarm.Config.Settings.FindBot("SpareDailyItems")!.Tooltip;
	Check("spread: \"Items per look, human mode\" and \"Items a day, at most\" say a human-mode account spreads them through its day",
		spPerLookTip.Contains("spread", StringComparison.Ordinal) && spDailyTip.Contains("spread", StringComparison.Ordinal), spPerLookTip + " | " + spDailyTip);

	// ── the market asked to slow down: the preview says when pricing resumes, not "about 7 min"
	{
		const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
		Type pb = typeof(GamerFarm.PriceBook);
		FieldInfo coolUntilF = pb.GetField("_coolUntil", All)!, coolLoadedF = pb.GetField("_coolLoaded", All)!, coolSecondsF = pb.GetField("_coolSeconds", All)!;
		object coolBefore = coolUntilF.GetValue(null)!, loadedBefore = coolLoadedF.GetValue(null)!, secondsBefore = coolSecondsF.GetValue(null)!;

		try {
			coolLoadedF.SetValue(null, true);
			coolUntilF.SetValue(null, DateTime.UtcNow.AddMinutes(32));
			coolSecondsF.SetValue(null, 30 * 60);
			string paused = GamerFarm.Core.SpareRun.PricingLine(48).ToEnglish();
			Check("pricing: while the market's pause stands - \"Steam asked to slow down, pricing resumes around 13:40\"",
				paused.StartsWith("still pricing 48 item(s) - Steam asked to slow down, pricing resumes around ", StringComparison.Ordinal) && !paused.Contains("min", StringComparison.Ordinal), paused);
			coolUntilF.SetValue(null, DateTime.MinValue);
			coolSecondsF.SetValue(null, 0);
			string going = GamerFarm.Core.SpareRun.PricingLine(48).ToEnglish();
			Check("pricing: with no pause, how long it has to go", going.StartsWith("still pricing 48 item(s) - about ", StringComparison.Ordinal), going);
		} finally {
			coolUntilF.SetValue(null, coolBefore);
			coolLoadedF.SetValue(null, loadedBefore);
			coolSecondsF.SetValue(null, secondsBefore);
		}
	}

	// ── a fake market: an item missing from the search pages isn't "nobody sells it" - it gets a single lookup
	string spRoot = Path.Combine(Path.GetTempPath(), "nf-spread-" + Guid.NewGuid().ToString("N"));
	string spRealRoot = GamerFarm.Config.ConfigStore.Root;
	Directory.CreateDirectory(Path.Combine(spRoot, "config"));

	try {
		GamerFarm.Config.ConfigStore.UseRoot(spRoot);
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.WalletRate.Reset();
		const int SpCad = 20;
		const uint SpG = 999950;
		GamerFarm.Core.WalletRate.Observe(SpCad, "1-r1", 10, 14, DateTime.UtcNow);
		GamerFarm.Core.WalletRate.Observe(SpCad, "1-r2", 20, 28, DateTime.UtcNow);
		GamerFarm.Core.WalletRate.Observe(SpCad, "1-r3", 50, 70, DateTime.UtcNow);
		var spAsked = new List<string>();
		// 15 in all: page one has ten, page two three (one with no listing at all), and two never show up on any page.
		string[] spOnPages = [.. Enumerable.Range(0, 12).Select(static n => $"Card{n}"), "Salt &amp; Pepper"];
		GamerFarm.Core.SparePrices.Get = (path, _) => {
			lock (spAsked) spAsked.Add(path);
			string q = Uri.UnescapeDataString(path);
			if (q.Contains("/market/search", StringComparison.Ordinal)) {
				int start = int.Parse(q[(q.IndexOf("&start=", StringComparison.Ordinal) + 7)..].Split('&')[0], System.Globalization.CultureInfo.InvariantCulture);
				var rows = spOnPages.Skip(start).Take(10).Select(n => new { hash_name = $"{SpG}-{n}", sell_listings = n == "Card11" ? 0 : 20, sell_price = n == "Card11" ? 0 : 10 });
				return Task.FromResult<(string?, bool)>((System.Text.Json.JsonSerializer.Serialize(new { success = true, start, pagesize = 10, total_count = 15, results = rows }), true));
			}
			string hash = q[(q.IndexOf("market_hash_name=", StringComparison.Ordinal) + 17)..];
			return Task.FromResult<(string?, bool)>((hash.EndsWith("Delisted", StringComparison.Ordinal) ? """{"success":false}"""
				: """{"success":true,"lowest_price":"CDN$ 0.14","volume":"16","median_price":"CDN$ 0.14"}""", true));
		};
		List<GamerFarm.Core.SpareItem> spItems = [.. spOnPages.Select(static n => n.Replace("&amp;", "&", StringComparison.Ordinal)).Concat(["Gone", "Delisted"])
			.Select((n, i) => new GamerFarm.Core.SpareItem((ulong) (500 + i), SpG, GamerFarm.Core.SpareKind.Card, $"{SpG}-{n}", n, true, true, 1, 2, 0))];
		var spRules = new GamerFarm.Core.SpareRules { On = true, Action = 2, NewDays = 0, MaxPriceCents = 50, KeepCopies = 0 };
		var spBadges = new GamerFarm.Core.SpareBadges(new Dictionary<uint, int> { [SpG] = 5 }, []);
		GamerFarm.Core.SparePlan SpPlan() => GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
			Items = spItems, Badges = spBadges, Rules = spRules, Received = _ => DateTime.UtcNow.AddDays(-30), Price = GamerFarm.Core.SpareRun.PriceFor(SpCad, spRules),
			Currency = SpCad, GemValue = _ => 1, Now = DateTime.UtcNow });

		Check("market search: every page asked", await GamerFarm.Core.SparePrices.PriceGameAsync(SpG, CancellationToken.None)
			&& spAsked.Count(static a => a.Contains("/market/search", StringComparison.Ordinal)) >= 2, string.Join(" ", spAsked));
		var spGone = spItems.Single(static i => i.Name == "Gone");
		var spZero = spItems.Single(static i => i.Name == "Card11");
		var spSalt = spItems.Single(static i => i.Name == "Salt & Pepper");
		Check("market search: an item that wasn't on the pages has no price yet - not \"nobody sells it\"",
			GamerFarm.Core.SparePrices.Of(spGone, SpCad) == null && GamerFarm.Core.SparePrices.MaySell(spGone));
		Check("market search: an item the market says has no listing at all is nobody sells it", GamerFarm.Core.SparePrices.Of(spZero, SpCad)?.Cents == 0);
		Check("market search: \"Salt &amp; Pepper\" on the page is the inventory's \"Salt & Pepper\"", GamerFarm.Core.SparePrices.ShortlistCents(spSalt) == 10);
		var spBefore = SpPlan();
		string spWhyGone = spBefore.Decisions.Single(d => d.Item.AssetId == spGone.AssetId).Why.ToEnglish();
		Check("market search: before its single lookup it's \"no fresh price yet\"", spWhyGone == "no fresh price yet - kept until it has one", spWhyGone);
		var spOrder = GamerFarm.Core.SpareRun.PricingOrder(spBefore, SpCad, spRules);
		Check("market search: the two not on the pages are next for a single lookup, and nothing the pages priced",
			spOrder.Select(static i => i.Name).Order().SequenceEqual(["Delisted", "Gone"]), string.Join(",", spOrder.Select(static i => i.Name)));
		Check("market search: they count as still to price", GamerFarm.Core.SpareRun.StillToPrice(spBefore, SpCad, spRules) == 2);

		spAsked.Clear();
		var spAfter = await GamerFarm.Core.SpareRun.PriceAsync(SpPlan, spItems, spRules, SpCad, 60, false, false, new FakeSpareSteam(), CancellationToken.None);
		var spSingles = spAsked.Where(static a => a.Contains("/market/priceoverview/", StringComparison.Ordinal)).ToList();
		Check("market search: one single lookup each for the two, and none for what the pages priced or said nobody sells",
			(spSingles.Count == 2) && spSingles.Any(static a => a.Contains("Gone", StringComparison.Ordinal)) && spSingles.Any(static a => a.Contains("Delisted", StringComparison.Ordinal)), string.Join(" ", spAsked));
		string Why(string name) => spAfter.Decisions.Single(d => d.Item.Name == name).Why.ToEnglish();
		Check("market search: the one the lookup priced is decided on it; the one it says isn't on the market is nobody sells it",
			(spAfter.Decisions.Single(static d => d.Item.Name == "Gone").Verdict == GamerFarm.Core.SpareVerdict.Sell)
			&& (Why("Delisted") == "nobody sells it, so there's no price - kept") && (Why("Card11") == "nobody sells it, so there's no price - kept"),
			$"{Why("Gone")} | {Why("Delisted")} | {Why("Card11")}");

		// ── the debug line names them, so it can be checked from the log
		var spLeft = new GamerFarm.Core.SparePlan([.. Enumerable.Range(0, 20).Select(n => new GamerFarm.Core.SpareDecision(
			new GamerFarm.Core.SpareItem((ulong) (900 + n), SpG, GamerFarm.Core.SpareKind.Card, $"{SpG}-Nob{n}", $"Nob{n}", true, true, 1, 2, 0),
			GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("nobody sells it, so there's no price - kept"))),
			new(new GamerFarm.Core.SpareItem(950, SpG, GamerFarm.Core.SpareKind.Card, $"{SpG}-Quiet", "Quiet", true, true, 1, 2, 0),
				GamerFarm.Core.SpareVerdict.Unpriced, new GamerFarm.Core.Said("no sale in the last day, so no real price - kept")),
			new(new GamerFarm.Core.SpareItem(951, SpG, GamerFarm.Core.SpareKind.Card, $"{SpG}-Kept", "Kept", true, true, 1, 2, 0),
				GamerFarm.Core.SpareVerdict.NotSpare, new GamerFarm.Core.Said("a copy you keep"))]);
		string spAlone = GamerFarm.Core.SpareRun.LeftAlone(spLeft);
		Check("debug line: \"nobody sells it\" and \"no sale in the last day\" name their items (15 at most), the others only a count",
			spAlone.Contains("20 nobody sells it, so there's no price - kept [Nob0", StringComparison.Ordinal) && spAlone.Contains("Nob14", StringComparison.Ordinal)
			&& !spAlone.Contains("Nob15", StringComparison.Ordinal) && spAlone.Contains("+5 more]", StringComparison.Ordinal)
			&& spAlone.Contains("1 no sale in the last day, so no real price - kept [Quiet", StringComparison.Ordinal)
			&& spAlone.Contains("1 a copy you keep", StringComparison.Ordinal) && !spAlone.Contains("Kept", StringComparison.Ordinal), spAlone);
		Check("debug line: cut at 300 characters, names and all", SpSrc("Core/SpareRun.cs").Contains("Columns.ClipChars(left, LeftAloneMax, \"...\")", StringComparison.Ordinal));
	} finally {
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.WalletRate.Reset();
		GamerFarm.Config.ConfigStore.UseRoot(spRealRoot);
		try { Directory.Delete(spRoot, true); } catch (IOException) { }
	}
}
}
