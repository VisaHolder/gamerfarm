using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── 1.8.0: money safety around a rollback to 1.7.x, sale reservations given back, the points ok carry-over once, 'spare hold' ──
internal static async Task Block236Async() {
	string feRealRoot = GamerFarm.Config.ConfigStore.Root;
	string feTmp = Path.Combine(Path.GetTempPath(), "nf-rollback-money-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(feTmp, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(feTmp);
	GamerFarm.Core.SpareLedger.ForgetLoaded();
	GamerFarm.Modules.PointsLedger.ForgetLoaded();

	try {
		string FeFile(string name) => Path.Combine(feTmp, "config", name + ".json");
		bool FeMirror(string name, string key) => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(FeFile(name)))![key]!.GetValue<bool>();
		bool FeHas(string name, string key) => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(FeFile(name)))!.AsObject().ContainsKey(key);

		// ── finding 1: what 1.7.x reads as "Sell duplicate cards" and "Open booster packs" ──
		bool FeSells(string name, bool spare, int action, bool ok) {
			GamerFarm.Core.SpareLedger.Load(name).Approved = ok;
			GamerFarm.Config.ConfigStore.SaveBot(name, new GamerFarm.Config.BotConfig { SpareItems = spare, SpareAction = action });

			return FeHas(name, "SellDuplicates");
		}

		// 1.8.6: no 1.7.x release is kept - the "Sell duplicate cards" mirror for a rollback to it is never written, whatever is set
		Check("1.8.6: \"Sell duplicate cards\" is never written for 1.7.x any more - on or off, with or without the ok",
			!FeSells("fe-m1", true, 0, false) && !FeSells("fe-m2", true, 1, true) && !FeSells("fe-m3", true, 3, true) && !FeSells("fe-m4", false, 0, true)
			&& !FeSells("fe-m5", true, 0, true) && !FeSells("fe-m6", true, 2, true));
		bool FeOpens(string name, int packs) {
			GamerFarm.Config.ConfigStore.SaveBot(name, new GamerFarm.Config.BotConfig { OpenBoosterPacks = packs });

			return FeMirror(name, "UnpackBoosterPacks");
		}

		Check("packs never / when worth more - 1.7.x doesn't open them; always - it does (1.7.3 only opens, no ok needed)",
			!FeOpens("fe-p0", 0) && !FeOpens("fe-p1", 1) && FeOpens("fe-p2", 2));
		Check("a config only in memory never says sell", !System.Text.Json.JsonSerializer.Serialize(new GamerFarm.Config.BotConfig { SpareItems = true }).Contains("\"SellDuplicates\":true", StringComparison.Ordinal));

		// ── finding 2 (and the robot one): coming forward after a rollback ──
		string[] fe180Only = ["OpenBoosterPacks", "SpendPoints", "BorrowFamilyCopy", "FamilyWaitMinutes", "WatchForScams", "WatchHealth", "BoosterCheckHours", "BoosterNeverOpen",
			"BoosterOpenNewDays", "BoosterSendTo", "BoosterUnopened"];
		string[] fe180Prefix = ["Spare", "Points", "Sale", "ScamWatch", "HealthAlert", "HealthM"];
		void FeAs173(string name, Action<System.Text.Json.Nodes.JsonObject>? change = null) {
			var j = (System.Text.Json.Nodes.JsonObject) System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(FeFile(name)))!;

			foreach (string k in j.Select(static p => p.Key).Where(k => fe180Only.Contains(k) || fe180Prefix.Any(p => k.StartsWith(p, StringComparison.Ordinal))).ToList()) {
				j.Remove(k);
			}

			change?.Invoke(j);
			File.WriteAllText(FeFile(name), j.ToJsonString());
		}

		void FeNoCopies() {
			foreach (string f in Directory.Exists(GamerFarm.Core.Rollback.Folder) ? Directory.GetFiles(GamerFarm.Core.Rollback.Folder) : []) {
				File.Delete(f);
			}
		}

		FeNoCopies();
		GamerFarm.Core.SpareLedger.Load("fe-r1").Approved = true;
		GamerFarm.Config.ConfigStore.SaveBot("fe-r1", new GamerFarm.Config.BotConfig { SpareItems = true, SpareKeepCopies = 3, OpenBoosterPacks = 2 });
		GamerFarm.Core.Rollback.Snapshot("v1.7.3");
		FeAs173("fe-r1", static j => { j["SellDuplicates"] = false; j["UnpackBoosterPacks"] = false; });   // both turned off on 1.7.3
		GamerFarm.Core.Rollback.RestoreMissing("1.8.0");
		var feR1 = GamerFarm.Config.ConfigStore.LoadBot("fe-r1")!;
		Check("1.8.6: \"Sell duplicate cards\" isn't read back from a 1.7.x rollback any more - spare items comes back as it was", feR1.SpareItems);
		Check("\"Open booster packs\" turned off on 1.7.3 stays off coming forward (never)", feR1.OpenBoosterPacks == 0, $"{feR1.OpenBoosterPacks}");
		Check("the rest of spare items still comes back from the copy", feR1.SpareKeepCopies == 3, $"{feR1.SpareKeepCopies}");

		FeNoCopies();
		GamerFarm.Config.ConfigStore.SaveBot("fe-r2", new GamerFarm.Config.BotConfig { SpareItems = false, SpareAction = 1, OpenBoosterPacks = 1 });
		GamerFarm.Core.Rollback.Snapshot("v1.7.3");
		FeAs173("fe-r2", static j => { j["SellDuplicates"] = true; j["UnpackBoosterPacks"] = true; });   // both turned on on 1.7.3
		GamerFarm.Core.Rollback.RestoreMissing("1.8.0");
		var feR2 = GamerFarm.Config.ConfigStore.LoadBot("fe-r2")!;
		Check("turned on on 1.7.3 - spare items comes forward OFF until it's turned on through its preview (never on-but-waiting), packs always",
			!feR2.SpareItems && (feR2.OpenBoosterPacks == 2) && !GamerFarm.Core.SpareLedger.Load("fe-r2").Approved, $"{feR2.SpareItems} {feR2.OpenBoosterPacks}");

		FeNoCopies();
		GamerFarm.Core.SpareLedger.Load("fe-r3").Approved = true;
		GamerFarm.Config.ConfigStore.SaveBot("fe-r3", new GamerFarm.Config.BotConfig { SpareItems = true, SpareAction = 1, OpenBoosterPacks = 1 });
		GamerFarm.Core.Rollback.Snapshot("v1.7.3");
		FeAs173("fe-r3");   // nothing changed on 1.7.3
		GamerFarm.Core.Rollback.RestoreMissing("1.8.0");
		var feR3 = GamerFarm.Config.ConfigStore.LoadBot("fe-r3")!;
		Check("nothing changed on 1.7.3 - everything comes back as it was", feR3.SpareItems && (feR3.SpareAction == 1) && (feR3.OpenBoosterPacks == 1));

		FeNoCopies();
		GamerFarm.Config.ConfigStore.SaveBot("fe-r4", new GamerFarm.Config.BotConfig { SpendPoints = false, OpenBoosterPacks = 0 });   // a robot: both on by default
		GamerFarm.Core.Rollback.Snapshot("v1.7.3");
		FeAs173("fe-r4");
		GamerFarm.Core.Rollback.RestoreMissing("1.8.0");
		var feR4 = GamerFarm.Config.ConfigStore.LoadBot("fe-r4")!;
		Check("a robot with Steam Points spending off and packs never keeps both after a rollback and an update again",
			!feR4.SpendPoints && (feR4.OpenBoosterPacks == 0), $"SpendPoints={feR4.SpendPoints} packs={feR4.OpenBoosterPacks}");
		FeNoCopies();

		// ── findings 3-4: what's counted against today's caps is what really happened ──
		DateTime feNow = new(2026, 10, 12, 15, 0, 0, DateTimeKind.Local);
		GamerFarm.Core.SpareItem FeItem(ulong id, GamerFarm.Core.SpareKind kind) => new(id, 440, kind, $"440-Card{id}", $"Card{id}", true, true, 1, 2, 0);
		GamerFarm.Core.SpareDecision FeSell(ulong id, GamerFarm.Core.SpareKind kind = GamerFarm.Core.SpareKind.Card) =>
			new(FeItem(id, kind), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("spare"), 10 * (int) id, 0, 9, 7);
		GamerFarm.Core.SpareDecision FeGems(ulong id) => new(FeItem(id, GamerFarm.Core.SpareKind.Card), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("spare"), 5, 40);
		var feRules = new GamerFarm.Core.SpareRules { On = true, PerRun = 10, DailyItems = 50, DailyValueCents = 10_000 };

		var feL1 = GamerFarm.Core.SpareLedger.Load("fe-s1");
		feL1.Approved = true;
		var feD1 = await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([FeSell(1), FeSell(2), FeSell(3)]), feRules, feL1, new FakeSpareSteamPartial { ListOnly = 1 }, "fe-s1", () => feNow, CancellationToken.None);
		Check("1 of 3 listed (the seller stopped part way) - only 1 stays counted", (feD1.Sold == 1) && (feL1.DoneItems == 1), $"listed {feD1.Sold}, counted {feL1.DoneItems}");
		Check("...and the value counted is never less than what went up (the cheapest are given back)", feL1.DoneCents == 30, $"{feL1.DoneCents}");
		var feL1b = GamerFarm.Core.SpareLedger.Load("fe-s1b");
		feL1b.Approved = true;
		await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([FeSell(1), FeSell(2)]), feRules, feL1b, new FakeSpareSteamPartial { ListOnly = 0 }, "fe-s1b", () => feNow, CancellationToken.None);
		Check("none listed (refused, or claimed) - nothing counted", (feL1b.DoneItems == 0) && (feL1b.DoneCents == 0), $"{feL1b.DoneItems}");

		var feL2 = GamerFarm.Core.SpareLedger.Load("fe-s2");
		feL2.Approved = true;
		GamerFarm.Core.SpareItem feSack = new(70, 753, GamerFarm.Core.SpareKind.GemSack, "753-Sack of Gems", "Sack of Gems", true, true, 1);
		await GamerFarm.Core.SpareRun.GemsAfterAsync([feSack], 4, 0, "", new FakeSpareSteamPartial { ListOnly = 0 }, _ => FeSell(7), feRules, feL2, () => feNow, "fe-s2", CancellationToken.None);
		Check("a sack of gems that didn't list isn't counted", feL2.DoneItems == 0, $"{feL2.DoneItems}");
		var feL3 = GamerFarm.Core.SpareLedger.Load("fe-s3");
		feL3.Approved = true;
		List<GamerFarm.Core.Spare.PackDecision> fePacks = [new(FeItem(80, GamerFarm.Core.SpareKind.BoosterPack), false, new GamerFarm.Core.Said("kept"), Disposable: true),
			new(FeItem(81, GamerFarm.Core.SpareKind.BoosterPack), false, new GamerFarm.Core.Said("kept"), Disposable: true)];
		await GamerFarm.Core.SpareRun.UnopenedAsync(fePacks, 2, "", new FakeSpareSteamPartial { ListOnly = 1 }, i => FeSell(i.AssetId - 70), feRules, feL3, () => feNow, CancellationToken.None, "fe-s3");
		Check("unopened packs - 1 of 2 listed, 1 counted", feL3.DoneItems == 1, $"{feL3.DoneItems}");

		var feL4 = GamerFarm.Core.SpareLedger.Load("fe-s4");
		feL4.Approved = true;
		bool feThrew = false;

		try {
			await GamerFarm.Core.SpareRun.ActAsync(new GamerFarm.Core.SparePlan([FeGems(1)]), feRules, feL4, new FakeSpareSteamPartial { GrindThrows = true }, "fe-s4", () => feNow, CancellationToken.None);
		} catch (HttpRequestException) {
			feThrew = true;
		}

		Check("turning one into gems threw - nothing stays counted (and the error still comes through)", feThrew && (feL4.DoneItems == 0) && (feL4.DoneCents == 0), $"{feL4.DoneItems}");

		// ── the scam watch hold is only said when something was held back ──
		var feHeld = new FakeSpareSteamPartial { Held = true };
		var feL5 = GamerFarm.Core.SpareLedger.Load("fe-s5");
		feL5.Approved = true;
		var feNone = await GamerFarm.Core.SpareRun.GemsAfterAsync([], 3, 0, "fe-other", feHeld, _ => null, feRules, feL5, () => feNow, "fe-s5", CancellationToken.None);
		var feNone4 = await GamerFarm.Core.SpareRun.GemsAfterAsync([], 4, 0, "", feHeld, _ => null, feRules, feL5, () => feNow, "fe-s5", CancellationToken.None);
		Check("hold line: held, no sacks to send or sell - nothing said", (feNone.Count == 0) && (feNone4.Count == 0), string.Join(" | ", feNone.Concat(feNone4).Select(static s => s.ToEnglish())));
		var feSome = await GamerFarm.Core.SpareRun.GemsAfterAsync([feSack], 3, 0, "fe-other", feHeld, _ => null, feRules, feL5, () => feNow, "fe-s5", CancellationToken.None);
		Check("hold line: held, with sacks to send - says so", (feSome.Count == 1) && feSome[0].ToEnglish().Contains("scam", StringComparison.OrdinalIgnoreCase), string.Join(" | ", feSome.Select(static s => s.ToEnglish())));
		var feNoSendTo = await GamerFarm.Core.SpareRun.UnopenedAsync(fePacks, 1, "", feHeld, _ => null, feRules, feL5, () => feNow, CancellationToken.None, "fe-s5");
		var feUnmarketable = await GamerFarm.Core.SpareRun.UnopenedAsync([new(FeItem(90, GamerFarm.Core.SpareKind.BoosterPack) with { Marketable = false }, false, new GamerFarm.Core.Said("kept"), Disposable: true)],
			2, "", feHeld, _ => null, feRules, feL5, () => feNow, CancellationToken.None, "fe-s5");
		var fePacksHeld = await GamerFarm.Core.SpareRun.UnopenedAsync(fePacks, 2, "", feHeld, _ => null, feRules, feL5, () => feNow, CancellationToken.None, "fe-s5");
		Check("hold line: held, packs with nowhere to go - nothing said; packs it would sell - says so",
			(feNoSendTo == null) && (feUnmarketable == null) && (fePacksHeld?.ToEnglish().Contains("scam", StringComparison.OrdinalIgnoreCase) == true), fePacksHeld?.ToEnglish() ?? "null");

		// ── finding 5: an ok in the settings counts once, the first time, and never after ──
		var feP = new GamerFarm.Core.Bot("fe-pts", new GamerFarm.Config.BotConfig());
		bool fePBefore = GamerFarm.Modules.PointsLedger.Approved(feP);
		feP.Cfg.PointsOk = true;   // as a reload of an account file with PointsOk in it would
		Check("no ok to move the first time - a PointsOk in the settings later never gives 'points ok'", !fePBefore && !GamerFarm.Modules.PointsLedger.Approved(feP));
		GamerFarm.Modules.PointsLedger.ForgetLoaded();
		Check("...after a restart too", !GamerFarm.Modules.PointsLedger.Approved(feP));
		await feP.DisposeAsync();
		var feP2 = new GamerFarm.Core.Bot("fe-pts2", new GamerFarm.Config.BotConfig { PointsOk = true });
		Check("an ok from before is still moved over the first time", GamerFarm.Modules.PointsLedger.Approved(feP2));
		await feP2.DisposeAsync();

		// ── finding 6: 'spare hold' ──
		var feMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var feBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(feMgr)!;
		var feH = new GamerFarm.Core.Bot("fe-hold", new GamerFarm.Config.BotConfig { SpareItems = true });
		feBots[feH.Name] = feH;
		GamerFarm.Config.ConfigStore.SaveBot(feH.Name, feH.Cfg);
		await Commands.RunAsync(feMgr, "spare ok fe-hold");
		bool feOkMirror = !FeHas("fe-hold", "SellDuplicates");
		string feHoldSaid = await Commands.RunAsync(feMgr, "spare hold fe-hold");
		Check("'spare hold' (the old word for off) turns it off and takes the ok back, and says so",
			!GamerFarm.Core.SpareLedger.Load("fe-hold").Approved && !feH.Cfg.SpareItems && feHoldSaid.Contains("Spare items is off", StringComparison.Ordinal), feHoldSaid);
		Check("...and nothing is written for 1.7.x either way (1.8.6)", feOkMirror && !FeHas("fe-hold", "SellDuplicates"));
		await Commands.RunAsync(feMgr, "gems fe-hold ok");
		await Commands.RunAsync(feMgr, "gems fe-hold hold");
		Check("either order, and as 'gems'", !GamerFarm.Core.SpareLedger.Load("fe-hold").Approved);
		Check("'spare hold' is allowed from Steam chat (it only stops things); 'spare ok' still isn't",
			!Commands.SteamChatRefusesAnswer(feMgr, "spare hold fe-hold") && !Commands.SteamChatRefusesAnswer(feMgr, "spare fe-hold hold") && Commands.SteamChatRefusesAnswer(feMgr, "spare ok fe-hold"));
		Check("the help says what 'spare on' and 'spare off' do - the old words aren't shown",
			Commands.Resolve("spare")?.Help is { } spareHelp && spareHelp.Contains("'spare off <account>' turns it off", StringComparison.Ordinal) && spareHelp.Contains("'spare on <account>' turns it on", StringComparison.Ordinal)
			&& !spareHelp.Contains("spare ok", StringComparison.Ordinal) && !spareHelp.Contains("spare hold", StringComparison.Ordinal));
		await feH.DisposeAsync();
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(feRealRoot);
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		GamerFarm.Modules.PointsLedger.ForgetLoaded();

		TestTemp.Gone(feTmp);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: the end-of-farming sweep and a scam watch hold, software asked again when its answer didn't come, the sale's queue item kept until claimed ──
internal static async Task Block237Async() {
	BindingFlags ffAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
	string ffRealRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig ffRealGlobal = GamerFarm.Config.Live.Global;
	string ffTmp = Path.Combine(Path.GetTempPath(), "nf-farming-sweep-" + Guid.NewGuid().ToString("N"));
	GamerFarm.Config.ConfigStore.UseRoot(ffTmp);
	GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig();

	try {
		var ffMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var ffBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(ffMgr)!;

		// ── finding 1: the sweep when farming finishes, while scam watch holds the account ──
		var fcfg = new GamerFarm.Config.BotConfig { SendOnFarmingFinished = true, TradeMasters = "76561198000000077" };
		var fbot = new GamerFarm.Core.Bot("sweep-farm", fcfg);
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(fbot, 76561198000000012UL);
		var fwatch = new GamerFarm.Modules.ScamWatch(fbot);
		var farmer = new GamerFarm.Modules.CardFarmer(fbot);
		fbot.AddModule(fwatch);
		fbot.AddModule(farmer);
		ffBots[fbot.Name] = fbot;
		Type ffFarmT = typeof(GamerFarm.Modules.CardFarmer);
		int ffSends = 0;
		ffFarmT.GetProperty("SendCards", ffAny)?.SetValue(farmer, (Func<Task<string>>) (() => {
			Interlocked.Increment(ref ffSends);
			return Task.FromResult("sweep: sent");
		}));
		ffFarmT.GetProperty("SweepSettle", ffAny)?.SetValue(farmer, (Func<TimeSpan>) (static () => TimeSpan.FromMilliseconds(10)));
		ffFarmT.GetProperty("HoldPoll", ffAny)?.SetValue(farmer, TimeSpan.FromMilliseconds(30));
		MethodInfo? ffFinished = ffFarmT.GetMethod("FinishedSweepAsync", ffAny);
		FieldInfo? ffSweeping = ffFarmT.GetField("_sweeping", ffAny);
		bool FfSweeping() => (ffSweeping != null) && ((int) ffSweeping.GetValue(farmer)! == 1);
		bool FfPending() => ffFarmT.GetField("_sweepPending", ffAny)?.GetValue(farmer) is true;
		void FfFarmedRun() {
			ffFarmT.GetField("_sweptThisRun", ffAny)!.SetValue(farmer, false);
			ffFarmT.GetField("_farmedThisRun", ffAny)!.SetValue(farmer, true);
		}
		Task FfFinish(bool logOut, CancellationToken ct) => ffFinished != null
			? (Task) ffFinished.Invoke(farmer, [logOut, ct])!
			: Task.FromException(new MissingMethodException("FinishedSweepAsync"));
		PropertyInfo ffCts = typeof(GamerFarm.Core.BotModule).GetProperty("Cts", ffAny)!;

		GamerFarm.Modules.ScamWatch.SavedLoginRefused(fbot, SteamKit2.EResult.AccessDenied, null);
		Check("sweep: the account is held for the checks below", GamerFarm.Modules.ScamWatch.HoldsTrades(fbot));

		// Not logging out: the sweep waits out the hold - with the farmer's own token, so a stop ends it.
		FfFarmedRun();
		using (var ffStop = new CancellationTokenSource()) {
			bool started = false;
			try {
				await FfFinish(false, ffStop.Token);
				started = SpinWait.SpinUntil(FfSweeping, TimeSpan.FromSeconds(3));
			} catch (Exception e) {
				Check("sweep: the finish runs", false, e.Message);
			}
			ffStop.Cancel();
			bool ended = SpinWait.SpinUntil(() => !FfSweeping(), TimeSpan.FromSeconds(3));
			Check("sweep: stopping the account while held ends the waiting sweep (not left looping for good)", started && ended, $"started {started}, ended {ended}");
			Check("sweep: ...nothing was sent, and the cards are left for the next finish or 'scamwatch ok'", (ffSends == 0) && FfPending());
		}

		// Two finishes (or a stop and a start) while held: one sweep on its way, and one send after 'ok'.
		using (var ffRun = new CancellationTokenSource()) {
			try {
				FfFarmedRun();
				await FfFinish(false, ffRun.Token);
				SpinWait.SpinUntil(FfSweeping, TimeSpan.FromSeconds(3));
				FfFarmedRun();
				await FfFinish(false, ffRun.Token);
			} catch (Exception e) {
				Check("sweep: two finishes run", false, e.Message);
			}
			ffCts.SetValue(farmer, ffRun);   // the farmer is running, so 'scamwatch ok' may start one too
			await Task.Delay(150);
			fwatch.Clear();
			SpinWait.SpinUntil(() => Volatile.Read(ref ffSends) > 0, TimeSpan.FromSeconds(3));
			await Task.Delay(300);
			Check("sweep: after 'scamwatch ok' the cards are sent exactly once (not once per leftover wait)", Volatile.Read(ref ffSends) == 1, $"{ffSends} send(s)");
			Check("sweep: ...and nothing is left owed", !FfPending() && !FfSweeping());
			ffCts.SetValue(farmer, null);
		}

		// Logging out when farming is done: never blocked by the hold - skipped, noted, and sent later.
		GamerFarm.Modules.ScamWatch.SavedLoginRefused(fbot, SteamKit2.EResult.AccessDenied, null);
		ffFarmT.GetProperty("SweepSettle", ffAny)?.SetValue(farmer, (Func<TimeSpan>) (static () => TimeSpan.FromMinutes(10)));
		int ffSentBefore = ffSends;
		long ffMark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		FfFarmedRun();
		Task ffLogOut = FfFinish(true, CancellationToken.None);
		bool ffQuick = await Task.WhenAny(ffLogOut, Task.Delay(TimeSpan.FromSeconds(3))) == ffLogOut;
		Check("sweep: logging out when farming is done isn't held up by a scam watch hold", ffQuick && ffLogOut.IsCompletedSuccessfully && (ffSends == ffSentBefore));
		List<string> ffSaid = [.. Log.Recent(500).Where(e => (e.Seq > ffMark) && (e.Source == fbot.Name)).Select(static e => e.Said.ToEnglish())];
		Check("sweep: ...it says the cards weren't sent and when they will be", FfPending()
			&& ffSaid.Any(static s => s.Contains("aren't sent before logging out", StringComparison.Ordinal) && s.Contains("scamwatch ok sweep-farm", StringComparison.Ordinal)), string.Join(" | ", ffSaid));
		ffFarmT.GetProperty("SweepSettle", ffAny)?.SetValue(farmer, (Func<TimeSpan>) (static () => TimeSpan.FromMilliseconds(10)));
		fwatch.Clear();   // logged out: the farmer isn't running, so nothing goes now
		await Task.Delay(200);
		Check("sweep: 'scamwatch ok' while logged out sends nothing then, and keeps it owed", (ffSends == ffSentBefore) && FfPending());
		ffFarmT.GetField("_farmedThisRun", ffAny)!.SetValue(farmer, false);   // the next start finds nothing new to farm
		try {
			await FfFinish(true, CancellationToken.None);
		} catch (MissingMethodException) {
			// reported by the checks
		}
		Check("sweep: ...the next finish sends it, once", (ffSends == ffSentBefore + 1) && !FfPending(), $"{ffSends - ffSentBefore}");
		try {
			await FfFinish(true, CancellationToken.None);
		} catch (MissingMethodException) {
			// reported by the checks
		}
		Check("sweep: ...and not again at the finish after that", ffSends == ffSentBefore + 1);

		// ── finding 2: software whose app info didn't come back is asked again - a few times a run at most ──
		var sbot = new GamerFarm.Core.Bot("sweep-soft", new GamerFarm.Config.BotConfig());
		Type ffLibT = typeof(GamerFarm.Core.Library);
		var sLicences = new Dictionary<uint, GamerFarm.Core.AppOwnership> {
			[930001] = new(DateTime.UtcNow.AddYears(-1), false, true, Permanent: true),   // answered the first time
			[930002] = new(DateTime.UtcNow.AddYears(-1), false, true, Permanent: true),   // no answer the first time, then answered
			[930003] = new(DateTime.UtcNow.AddYears(-1), false, true, Permanent: true)    // never answered
		};
		Dictionary<uint, int> sAsks = [];
		int sRead = 0;
		ffLibT.GetProperty("LicenceFeed", ffAny)!.SetValue(sbot.Library,
			(Func<Task<IReadOnlyDictionary<uint, GamerFarm.Core.AppOwnership>>>) (() => Task.FromResult<IReadOnlyDictionary<uint, GamerFarm.Core.AppOwnership>>(sLicences)));
		ffLibT.GetProperty("AppInfoFeed", ffAny)!.SetValue(sbot.Library, (Func<List<uint>, CancellationToken, Task<Dictionary<uint, (string Type, string Name)>>>) ((apps, _) => {
			Dictionary<uint, (string Type, string Name)> back = [];
			foreach (uint a in apps) {
				sAsks[a] = sAsks.GetValueOrDefault(a) + 1;
				if (a == 930001) {
					back[a] = ("Application", "FF Recorder");
				} else if ((a == 930002) && (sRead > 0)) {
					back[a] = ("Tool", "FF Editor");
				}
			}
			return Task.FromResult(back);
		}));
		MethodInfo ffReadSoft = ffLibT.GetMethod("ReadSoftwareAsync", ffAny)!;
		for (sRead = 0; sRead < 6; sRead++) {
			await (Task) ffReadSoft.Invoke(sbot.Library, [new List<GamerFarm.Core.Library.Entry>(), CancellationToken.None])!;
		}
		Check("software: an app whose answer came back is asked once a run", sAsks.GetValueOrDefault(930001u) == 1, $"{sAsks.GetValueOrDefault(930001u)}");
		Check("software: an app whose answer didn't come back is asked again at the next refresh, and then shows",
			(sAsks.GetValueOrDefault(930002u) == 2) && (sbot.Library.FindSoftware(930002)?.Name == "FF Editor"), $"{sAsks.GetValueOrDefault(930002u)} ask(s)");
		Check("software: an app Steam never answers for is asked at most 3 times a run, not at every refresh for good",
			sAsks.GetValueOrDefault(930003u) == 3, $"{sAsks.GetValueOrDefault(930003u)} ask(s)");

		// ── finding 3: the sale's queue item stays waiting until it's claimed ──
		var ecfg = new GamerFarm.Config.BotConfig { ClaimEventItems = false };
		var ebot = new GamerFarm.Core.Bot("sweep-events", ecfg);
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(ebot, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(ebot, 76561190000000613UL);
		var eWeb = (GamerFarm.Core.WebSession) typeof(GamerFarm.Core.Bot).GetProperty("Web", ffAny)!.GetValue(ebot)!;
		eWeb.Init(76561190000000613UL, "test-token");
		string eCan = "<html>busy</html>";   // Steam answered nonsense: the look fails
		int eClaims = 0;
		FakePing eSteam = new((req, _) => {
			string path = req.RequestUri!.AbsolutePath;
			bool claim = path.Contains("/ClaimItem/", StringComparison.Ordinal);
			if (claim) {
				Interlocked.Increment(ref eClaims);
			}
			string body = claim ? """{"response":{"reward_item":{"community_item_data":{"item_name":"FF Sale Sticker"}}}}""" : eCan;
			return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
		});
		typeof(GamerFarm.Core.WebSession).GetField("_http", ffAny)!.SetValue(eWeb, new HttpClient(eSteam, disposeHandler: false));
		var events = new GamerFarm.Modules.EventItems(ebot);
		ebot.AddModule(events);
		Type ffEvT = typeof(GamerFarm.Modules.EventItems);
		FieldInfo eDue = ffEvT.GetField("_queueItemDue", ffAny)!;
		MethodInfo? eLook = ffEvT.GetMethod("StickerLookAsync", ffAny);
		async Task<bool> ELook() => eLook != null ? await (Task<bool>) eLook.Invoke(events, [CancellationToken.None])! : throw new MissingMethodException("StickerLookAsync");
		eDue.SetValue(events, true);
		bool eFailed = false;
		try {
			await ELook();
		} catch (Exception e) when (e is System.Text.Json.JsonException or MissingMethodException) {
			eFailed = e is System.Text.Json.JsonException;
		}
		Check("queue item: a sticker look that fails keeps the queue item waiting", eFailed && (eDue.GetValue(events) is true) && (eClaims == 0), $"failed {eFailed}");
		eCan = """{"response":{"can_claim":true}}""";
		bool eGot = false;
		try {
			eGot = await ELook();
		} catch (Exception e) {
			Check("queue item: the next look runs", false, e.Message);
		}
		Check("queue item: ...the next look claims it, with free event items off", eGot && (eClaims == 1), $"{eClaims}");
		Check("queue item: ...and only then is it no longer waiting", eDue.GetValue(events) is false);
		try {
			await ELook();
		} catch (Exception e) {
			Check("queue item: a later look runs", false, e.Message);
		}
		Check("queue item: a later look doesn't claim again (free event items are off)", eClaims == 1, $"{eClaims}");
		eDue.SetValue(events, true);
		eCan = """{"response":{"can_claim":false,"next_claim_time":4102444800}}""";
		await events.StickerAsync(CancellationToken.None);   // 'freeitems': Steam says there's nothing to take now
		Check("queue item: a look where Steam says there's nothing to claim ends the wait (it's already taken)", (eDue.GetValue(events) is false) && (eClaims == 1));
	} finally {
		GamerFarm.Config.Live.Global = ffRealGlobal;
		GamerFarm.Config.ConfigStore.UseRoot(ffRealRoot);

		TestTemp.Gone(ffTmp);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: the login key follows the config folder (Linux/Mac: a locked backup opened into a fresh folder kept its secrets) ──
internal static void Block238() {
	string fgReal = GamerFarm.Config.ConfigStore.Root;
	string fgX = Path.Combine(Path.GetTempPath(), "nf-login-key-x-" + Guid.NewGuid().ToString("N"));
	string fgY = Path.Combine(Path.GetTempPath(), "nf-login-key-y-" + Guid.NewGuid().ToString("N"));
	MethodInfo fgForget = typeof(GamerFarm.Core.Secrets).GetMethod("ForgetKey", BindingFlags.Static | BindingFlags.NonPublic)!;

	try {
		GamerFarm.Config.ConfigStore.UseRoot(fgX);
		fgForget.Invoke(null, null);
		string inX = GamerFarm.Core.Secrets.Protect("sealed-in-x", "fg");
		GamerFarm.Config.ConfigStore.UseRoot(fgY);
		string inY = GamerFarm.Core.Secrets.Protect("sealed-in-y", "fg");
		Check("a secret saved after the config folder changes is sealed with that folder's own key",
			(OperatingSystem.IsWindows() || File.Exists(Path.Combine(fgY, "config", "state", "secret.key"))) && !GamerFarm.Core.Secrets.IsPlain(inY));
		fgForget.Invoke(null, null);   // the next start: only what's on disk in that folder
		Check("...so it opens there again from the key on disk", GamerFarm.Core.Secrets.Unprotect(inY) == "sealed-in-y");
		GamerFarm.Config.ConfigStore.UseRoot(fgX);
		Check("back in the first folder, its own key opens what was sealed there", GamerFarm.Core.Secrets.Unprotect(inX) == "sealed-in-x");
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(fgReal);
		fgForget.Invoke(null, null);

		foreach (string r in new[] { fgX, fgY }) {
			try { Directory.Delete(r, true); } catch { /* a temp folder */ }
		}
	}
}

// ── 1.8.0: Steam Guard from Steam's two-factor service (ITwoFactorService/QueryStatus), not the shield picture ──
internal static async Task Block239Async() {
	BindingFlags fiAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
	void FiSet(object o, string prop, object? v) => o.GetType().GetProperty(prop, fiAny)!.SetValue(o, v);
	string fiSamples = Path.Combine(AppContext.BaseDirectory, "samples", "scamwatch");
	string FiPage(string name) => File.ReadAllText(Path.Combine(fiSamples, name));
	string fiRealRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig fiRealGlobal = GamerFarm.Config.Live.Global;
	string fiTmp = Path.Combine(Path.GetTempPath(), "nf-steam-guard-" + Guid.NewGuid().ToString("N"));
	List<(Topic Topic, string Source, string Text)> fiHeard = [];
	Action<Topic, string, string> fiListen = (topic, source, text) => {
		lock (fiHeard) {
			fiHeard.Add((topic, source, text));
		}
	};
	int FiHeard(string source, Topic topic) {
		lock (fiHeard) {
			return fiHeard.Count(h => (h.Source == source) && (h.Topic == topic));
		}
	}
	Log.Published += fiListen;
	GamerFarm.Config.ConfigStore.UseRoot(fiTmp);
	GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig();

	try {
		var fiMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var fiBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fiMgr)!;
		string fiOn = FiPage("twofactor-on.json"), fiEmail = FiPage("twofactor-email.json"), fiOff = FiPage("twofactor-off.json"), fiErr = FiPage("twofactor-error.json");

		// The saved answers, real-shaped (fake ids).
		Check("QueryStatus with the authenticator on reads as the phone app", GamerFarm.Modules.ScamWatch.ParseTwoFactor(fiOn) == "phone app");
		Check("QueryStatus with no authenticator and email codes reads as email", GamerFarm.Modules.ScamWatch.ParseTwoFactor(fiEmail) == "email");
		Check("QueryStatus with no authenticator and no Steam Guard reads as off", GamerFarm.Modules.ScamWatch.ParseTwoFactor(fiOff) == "off");
		Check("an empty answer, an error page, nothing, broken JSON or a self-contradicting answer is unknown - never off",
			(GamerFarm.Modules.ScamWatch.ParseTwoFactor(fiErr) == "") && (GamerFarm.Modules.ScamWatch.ParseTwoFactor(FiPage("twofactor-unauthorized.html")) == "")
			&& (GamerFarm.Modules.ScamWatch.ParseTwoFactor(null) == "") && (GamerFarm.Modules.ScamWatch.ParseTwoFactor("{\"response\":") == "")
			&& (GamerFarm.Modules.ScamWatch.ParseTwoFactor("{\"response\":{\"state\":0,\"steamguard_scheme\":2}}") == ""));

		// The account page as the live accounts showed it: email and phone read, no shield picture Steam Guard can be read from.
		string fiNoShield = FiPage("account.html").Replace("<img src=\"https://store.akamai.steamstatic.com/public/images/account/sg_good.png\">", "")
			.Replace("Protected by Steam Guard Mobile Authenticator", "Manage");
		Check("the live-shaped account page reads email and phone but no Steam Guard", GamerFarm.Modules.ScamWatch.ParseDetails(fiNoShield) is { Phone: "42", Guard: "" });

		Dictionary<string, string?> fiPages = new() {
			[GamerFarm.Modules.ScamWatch.ApiKeyPageUrl] = FiPage("apikey-none.html"),
			[GamerFarm.Modules.ScamWatch.DevicesPageUrl] = FiPage("devices.html"),
			[GamerFarm.Modules.ScamWatch.AccountPageUrl] = fiNoShield
		};
		GamerFarm.Modules.ScamWatch FiWatch(string name, Func<string?> answer, List<Dictionary<string, string>>? asked = null) {
			var b = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig { ScamWatchCancelOffers = false });
			var w = new GamerFarm.Modules.ScamWatch(b);
			b.AddModule(w);
			fiBots[b.Name] = b;
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(b, 76561198000000099UL);
			FiSet(w, "Fetch", (Func<Uri, CancellationToken, Task<string?>>) ((u, _) => Task.FromResult(fiPages.GetValueOrDefault(u.ToString()))));
			FiSet(w, "GuardQuery", (Func<Dictionary<string, string>, CancellationToken, Task<string?>>) ((form, _) => {
				asked?.Add(form);

				return Task.FromResult(answer());
			}));

			return w;
		}

		string? fiAnswer = fiErr;
		List<Dictionary<string, string>> fiAsked = [];
		var watch = FiWatch("guard-scam", () => fiAnswer, fiAsked);
		string sname = "guard-scam";
		long mark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		var hits = await watch.CheckAsync();
		Check("QueryStatus is asked for this account's own Steam ID", (fiAsked.Count == 1) && (fiAsked[0].GetValueOrDefault("steamid") == "76561198000000099"));
		Check("a failed first read stays unknown and is quiet", (hits.Count == 0) && (watch.LastDetails is { Guard: "", Phone: "42" }), watch.LastDetails?.ToString() ?? "null");
		fiAnswer = fiOn;
		hits = await watch.CheckAsync();
		Check("unknown -> phone app doesn't alert", (hits.Count == 0) && (FiHeard(sname, Topic.ScamWatch) == 0) && (watch.LastDetails?.Guard == "phone app"), string.Join(",", hits));
		List<Log.Entry> said = [.. Log.Recent(500).Where(e => (e.Seq > mark) && (e.Source == sname) && (e.Level == "DEBUG"))];
		Check("a debug line says which source gave Steam Guard - and carries no token or id",
			said.Any(static e => e.Said.ToEnglish().Contains("Steam Guard read from Steam's two-factor service", StringComparison.Ordinal))
			&& said.Any(static e => e.Said.ToEnglish().Contains("Steam Guard not known this time", StringComparison.Ordinal))
			&& !said.Any(static e => e.Said.ToEnglish().Contains("76561198000000099", StringComparison.Ordinal) || e.Said.ToEnglish().Contains("token", StringComparison.OrdinalIgnoreCase)),
			string.Join(" | ", said.Select(static e => e.Said.ToEnglish())));
		hits = await watch.CheckAsync();
		Check("the same state again is quiet", hits.Count == 0);
		fiAnswer = fiEmail;
		hits = await watch.CheckAsync();
		Check("the authenticator removed (phone app -> email codes) alerts", (hits.Count == 1) && (hits[0].Kind == "guard") && (hits[0].Detail == "email")
			&& (FiHeard(sname, Topic.ScamWatch) == 1), string.Join(",", hits));
		hits = await watch.CheckAsync();
		Check("...exactly once", (hits.Count == 0) && (FiHeard(sname, Topic.ScamWatch) == 1));
		watch.Clear();
		fiAnswer = null;
		fiPages[GamerFarm.Modules.ScamWatch.AccountPageUrl] = FiPage("account.html").Replace("sg_good", "sg_poor").Replace("Mobile Authenticator", "");
		hits = await watch.CheckAsync();
		Check("a failed read doesn't alert - not even with the page's shield saying something else once Steam's service has answered",
			(hits.Count == 0) && (FiHeard(sname, Topic.ScamWatch) == 1) && (watch.LastDetails?.Guard == "email"), watch.LastDetails?.ToString() ?? "null");
		fiAnswer = fiErr;
		hits = await watch.CheckAsync();
		fiAnswer = "<html>502 Bad Gateway</html>";
		hits.AddRange(await watch.CheckAsync());
		Check("an empty answer or an error page doesn't alert either", (hits.Count == 0) && (FiHeard(sname, Topic.ScamWatch) == 1));
		FiSet(watch, "GuardQuery", (Func<Dictionary<string, string>, CancellationToken, Task<string?>>) ((_, _) => throw new HttpRequestException("fake: no network")));
		hits = await watch.CheckAsync();
		Check("a read that throws doesn't alert, and the rest of the look still runs", (hits.Count == 0) && (watch.LastDetails?.Phone == "42") && (watch.LastDetails?.Guard == "email"));

		// The first reading after the update: the page's old guess is not compared with Steam's answer.
		fiAnswer = null;
		fiPages[GamerFarm.Modules.ScamWatch.AccountPageUrl] = FiPage("account.html").Replace("sg_good", "sg_fair").Replace("Mobile Authenticator", "");
		var upd = FiWatch("guard-update", () => fiAnswer);
		await upd.CheckAsync();
		Check("before Steam's service answers, the page's own guess is kept (the fallback)", upd.LastDetails?.Guard == "email");
		fiAnswer = fiOn;
		hits = await upd.CheckAsync();
		Check("the first answer from Steam's service is a baseline - no alert even when the page guessed differently", (hits.Count == 0) && (FiHeard("guard-update", Topic.ScamWatch) == 0)
			&& (upd.LastDetails?.Guard == "phone app"));
		fiAnswer = fiOff;
		hits = await upd.CheckAsync();
		Check("after that a real change alerts (phone app -> off)", (hits.Count == 1) && (hits[0].Detail == "off"));
		fiPages[GamerFarm.Modules.ScamWatch.AccountPageUrl] = fiNoShield;

		// Health's Guard item and alert use the same reading.
		GamerFarm.Modules.AccountHealth FiHealth(string name) {
			var h = new GamerFarm.Modules.AccountHealth(fiBots[name]);
			fiBots[name].AddModule(h);
			FiSet(h, "Fetch", (Func<Uri, CancellationToken, Task<string?>>) ((_, _) => Task.FromResult<string?>(FiPage("market-open.html"))));
			FiSet(h, "LevelOf", (Func<Task<uint?>>) (() => Task.FromResult<uint?>(10)));
			FiSet(h, "HoldOf", (Func<CancellationToken, Task<TimeSpan?>>) (_ => Task.FromResult<TimeSpan?>(TimeSpan.Zero)));

			return h;
		}
		fiAnswer = fiErr;
		var hw = FiWatch("guard-health", () => fiAnswer);
		var hh = FiHealth("guard-health");
		await hw.CheckAsync();
		var hf = await hh.CheckAsync();
		Check("health: a failed read leaves the Guard item unknown", (hf.Guard == "")
			&& !GamerFarm.Modules.AccountHealth.Assess(hf).Any(static i => (i.Key == "guard") && (i.Level != GamerFarm.Modules.AccountHealth.Level.Unknown)));
		fiAnswer = fiOn;
		await hw.CheckAsync();
		hf = await hh.CheckAsync();
		Check("health: unknown -> phone app fills the Guard item, no alert", (hf.Guard == "phone app") && (FiHeard("guard-health", Topic.Health) == 0)
			&& GamerFarm.Modules.AccountHealth.Assess(hf).Any(static i => (i.Key == "guard") && (i.Level == GamerFarm.Modules.AccountHealth.Level.Good)), hf.ToString());
		fiAnswer = fiEmail;
		await hw.CheckAsync();
		hf = await hh.CheckAsync();
		Check("health: phone app -> email codes alerts once", (hf.Guard == "email") && (FiHeard("guard-health", Topic.Health) == 1), hf.ToString());
		fiAnswer = null;
		await hw.CheckAsync();
		hf = await hh.CheckAsync();
		Check("health: a failed read doesn't alert and keeps what was known", (hf.Guard == "email") && (FiHeard("guard-health", Topic.Health) == 1));

		fiPages[GamerFarm.Modules.ScamWatch.AccountPageUrl] = FiPage("account.html");   // the page guessed "phone app"
		var huw = FiWatch("guard-health-update", () => fiAnswer);
		var huh = FiHealth("guard-health-update");
		await huw.CheckAsync();
		hf = await huh.CheckAsync();
		Check("health: before Steam's service answers, the page's guess is health's Guard", hf.Guard == "phone app");
		fiAnswer = fiEmail;
		await huw.CheckAsync();
		hf = await huh.CheckAsync();
		Check("health: the first answer from Steam's service is a baseline - no alert", (hf.Guard == "email") && (FiHeard("guard-health-update", Topic.Health) == 0), hf.ToString());
		fiAnswer = fiOff;
		await huw.CheckAsync();
		hf = await huh.CheckAsync();
		Check("health: ...after that email -> off alerts once", (hf.Guard == "off") && (FiHeard("guard-health-update", Topic.Health) == 1), hf.ToString());
		fiPages[GamerFarm.Modules.ScamWatch.AccountPageUrl] = fiNoShield;
	} finally {
		Log.Published -= fiListen;
		GamerFarm.Config.Live.Global = fiRealGlobal;
		GamerFarm.Config.ConfigStore.UseRoot(fiRealRoot);

		TestTemp.Gone(fiTmp);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: a daily backup due just before midnight that the check only sees after it, a long sleep, and the backup tests on every PC name ──
internal static async Task Block240Async() {
	const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
	static string K(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
	DateTime d0 = new(2026, 10, 20);

	// A PC name whose day d0 backup lands at 23:57 (23:00 plus up to 60 minutes later).
	var g57 = new GamerFarm.Config.GlobalConfig { BackupAuto = true, BackupHour = 23, BackupJitterMinutes = 60, BackupRetryMinutes = 60 };
	string seed57 = Enumerable.Range(0, 100_000).Select(i => "fh-pc-" + i).First(x => GamerFarm.Core.BackupSchedule.Jitter(d0, 60, x) == 57);
	DateTime at2357 = GamerFarm.Core.BackupSchedule.DueOn(d0, g57, seed57);
	DateTime at0005 = d0.AddDays(1).AddMinutes(5);
	var prevDone = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(d0.AddDays(-1)), LastOk = true };
	var thatDone = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(d0), LastOk = true };
	Check("backup: a day's time at 23:57 seen first at 00:05 - still owed, and it counts for the day before",
		(at2357 == d0.AddHours(23).AddMinutes(57)) && GamerFarm.Core.BackupSchedule.Due(at0005, g57, prevDone, seed57)
		&& GamerFarm.Core.BackupSchedule.SlotDay(at0005, g57, prevDone, seed57) == d0, $"{at2357:u}");
	Check("backup: 23:57's backup already done - nothing runs at 00:05, nor later that day before its own time",
		!GamerFarm.Core.BackupSchedule.Due(at0005, g57, thatDone, seed57) && !GamerFarm.Core.BackupSchedule.Due(d0.AddDays(1).AddHours(22), g57, thatDone, seed57)
		&& GamerFarm.Core.BackupSchedule.Due(GamerFarm.Core.BackupSchedule.DueOn(d0.AddDays(1), g57, seed57), g57, thatDone, seed57));
	var failedLate = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(d0.AddDays(-1)), LastOk = false, LastTry = at2357 };
	Check("backup: 23:57's failed - past midnight it still waits 'Try again after', then tries that day's again",
		!GamerFarm.Core.BackupSchedule.Due(at0005, g57, failedLate, seed57) && GamerFarm.Core.BackupSchedule.Due(at2357.AddMinutes(61), g57, failedLate, seed57));
	DateTime wake = d0.AddDays(3).AddHours(10);   // asleep from d0 10:00 to d0+3 10:00 - days d0, d0+1 and d0+2 all missed
	var beforeSleep = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(d0.AddDays(-1)), LastOk = true };
	Check("backup: after a 3-day sleep only the latest missed day is owed",
		GamerFarm.Core.BackupSchedule.Due(wake, g57, beforeSleep, seed57) && GamerFarm.Core.BackupSchedule.SlotDay(wake, g57, beforeSleep, seed57) == d0.AddDays(2));

	// The same, for real: the minute checks write the files.
	string fhReal = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig fhRealGlobal = GamerFarm.Config.Live.Global;
	string fhRoot = Path.Combine(Path.GetTempPath(), "nf-backup-midnight-" + Guid.NewGuid().ToString("N"));
	var tick = typeof(GamerFarm.Core.BackupSchedule).GetMethod("TickAsync", S)!;
	int Files() => Directory.Exists(GamerFarm.Core.Backup.Folder) ? Directory.GetFiles(GamerFarm.Core.Backup.Folder, "*.nfbackup").Length : 0;
	try {
		GamerFarm.Config.ConfigStore.UseRoot(fhRoot);
		GamerFarm.Core.BackupSchedule.Reset();
		GamerFarm.Config.ConfigStore.SaveGlobal(new GamerFarm.Config.GlobalConfig {
			WebEnabled = false, BackupAuto = true, BackupPassword = "fh-backup-password-31", BackupHour = 23, BackupJitterMinutes = 60, BackupRetryMinutes = 60, BackupKeep = 30
		});
		GamerFarm.Config.Live.Global = GamerFarm.Config.ConfigStore.LoadGlobal();
		GamerFarm.Core.BackupSchedule.State.LastDay = K(d0.AddDays(-1));

		foreach (DateTime t in new[] { at0005, at0005.AddMinutes(1), at0005.AddHours(6) }) { await (Task) tick.Invoke(null, [t, seed57])!; }
		Check("backup: 23:57's backup, first checked at 00:05 - one file, counted for the day before, not again after",
			(Files() == 1) && (GamerFarm.Core.BackupSchedule.State.LastDay == K(d0)) && GamerFarm.Core.BackupSchedule.State.LastOk,
			$"{Files()} files, day {GamerFarm.Core.BackupSchedule.State.LastDay}");

		// Asleep for three days from just after that one: one catch-up on waking, then nothing until the next day's time.
		DateTime sleepWake = at0005.AddDays(3).AddHours(5);
		DateTime nextTime = GamerFarm.Core.BackupSchedule.DueOn(sleepWake.Date, GamerFarm.Config.Live.Global, seed57);
		for (DateTime t = sleepWake; t < nextTime; t = t.AddMinutes(t < sleepWake.AddMinutes(5) ? 1 : 30)) { await (Task) tick.Invoke(null, [t, seed57])!; }
		Check("backup: after a 3-day sleep one catch-up runs - not one per missed day, and not again before the next day's time",
			(Files() == 2) && (GamerFarm.Core.BackupSchedule.State.LastDay == K(sleepWake.Date.AddDays(-1))),
			$"{Files()} files, day {GamerFarm.Core.BackupSchedule.State.LastDay}");
		await (Task) tick.Invoke(null, [nextTime, seed57])!;
		Check("backup: after the catch-up, the next day's runs at its time", (Files() == 3) && (GamerFarm.Core.BackupSchedule.State.LastDay == K(sleepWake.Date)), $"{Files()} files");
		Check("backup: 'Next one' after the catch-up is the next day's time, not now",
			GamerFarm.Core.BackupSchedule.Next(nextTime.AddMinutes(1), GamerFarm.Config.Live.Global, seed57) == GamerFarm.Core.BackupSchedule.DueOn(sleepWake.Date.AddDays(1), GamerFarm.Config.Live.Global, seed57));
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(fhReal);
		GamerFarm.Config.Live.Global = fhRealGlobal;
		GamerFarm.Core.BackupSchedule.Reset();
		typeof(GamerFarm.Core.Secrets).GetMethod("ForgetKey", S)!.Invoke(null, null);
		try { Directory.Delete(fhRoot, true); } catch { /* a temp folder */ }
	}

	// 50 PC names: the minute checks over 3 weeks - with a 3-day sleep, a sleep over midnight and one past a late time -
	// run each day's backup exactly when it was owed and the PC was awake, never a day twice, never two after a sleep;
	// and the FB checks that depended on the PC name hold for every one.
	var configs = new[] {
		new GamerFarm.Config.GlobalConfig { BackupAuto = true, BackupHour = 23, BackupJitterMinutes = 180, BackupRetryMinutes = 60 },
		new GamerFarm.Config.GlobalConfig { BackupAuto = true, BackupHour = 23, BackupJitterMinutes = 60, BackupRetryMinutes = 60 },
		new GamerFarm.Config.GlobalConfig { BackupAuto = true, BackupHour = 4, BackupJitterMinutes = 30, BackupRetryMinutes = 60 },
		new GamerFarm.Config.GlobalConfig { BackupAuto = true, BackupHour = 0, BackupJitterMinutes = 180, BackupRetryMinutes = 60 },
	};
	(DateTime From, DateTime To)[] asleep = [
		(d0.AddDays(5).AddHours(12), d0.AddDays(8).AddHours(12)),
		(d0.AddDays(11).AddHours(22), d0.AddDays(12).AddMinutes(5)),
		(d0.AddDays(15).AddHours(23).AddMinutes(10), d0.AddDays(16).AddHours(1)),
	];
	DateTime simFrom = d0.AddMinutes(5), simTo = d0.AddDays(21);
	string? simBad = null, fbBad = null;
	for (int n = 0; n < 50; n++) {
		string seed = "fh-seed-" + n;
		foreach (var cfg in configs) {
			var st = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(d0.AddDays(-3)), LastOk = true };
			var ran = new List<string>();
			var awake = new List<DateTime>();
			for (DateTime t = simFrom; t < simTo; t = t.AddMinutes(10)) {
				if (asleep.Any(a => (t >= a.From) && (t < a.To))) { continue; }
				awake.Add(t);
				if (GamerFarm.Core.BackupSchedule.Due(t, cfg, st, seed)) {
					string day = K(GamerFarm.Core.BackupSchedule.SlotDay(t, cfg, st, seed));
					ran.Add(day);
					st.LastDay = day; st.LastAt = t; st.LastTry = t; st.LastOk = true;
				}
			}
			// Owed: a day with an awake check between its time and the next day's.
			var owed = Enumerable.Range(-3, 26).Select(i => d0.AddDays(i))
				.Where(d => awake.Any(t => (t >= GamerFarm.Core.BackupSchedule.DueOn(d, cfg, seed)) && (t < GamerFarm.Core.BackupSchedule.DueOn(d.AddDays(1), cfg, seed))))
				.Select(K).ToList();
			if (!ran.SequenceEqual(owed)) {
				simBad ??= $"{seed} {cfg.BackupHour}h+{cfg.BackupJitterMinutes}: ran [{string.Join(",", ran)}] owed [{string.Join(",", owed)}]";
				break;
			}
		}
		// FB's checks, on this PC name.
		var gm = configs[0];
		DateTime late = new(2026, 10, 1);
		while (GamerFarm.Core.BackupSchedule.Jitter(late, 180, seed) <= 75) { late = late.AddDays(1); }
		DateTime lateDue = GamerFarm.Core.BackupSchedule.DueOn(late, gm, seed);
		var dayBefore = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(late.AddDays(-1)), LastOk = true };
		var lateDone = new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(late), LastOk = true };
		// FB's "a check while one is being written": the check 5 minutes after a day's time finds it due - on every day of a month.
		DateTime? notDue = Enumerable.Range(1, 30).Select(i => late.AddDays(i))
			.Select(d => (DateTime?) d).FirstOrDefault(d => !GamerFarm.Core.BackupSchedule.Due(GamerFarm.Core.BackupSchedule.DueOn(d!.Value, gm, seed).AddMinutes(5), gm,
				new GamerFarm.Core.BackupSchedule.RunState { LastDay = K(d.Value.AddDays(-1)), LastOk = true }, seed));
		if (!(GamerFarm.Core.BackupSchedule.Due(lateDue, gm, dayBefore, seed) && !GamerFarm.Core.BackupSchedule.Due(lateDue.AddMinutes(-1), gm, dayBefore, seed)
			&& !GamerFarm.Core.BackupSchedule.Due(lateDue.AddHours(12), gm, lateDone, seed)
			&& GamerFarm.Core.BackupSchedule.Due(GamerFarm.Core.BackupSchedule.DueOn(late.AddDays(1), gm, seed), gm, lateDone, seed)
			&& (notDue == null))) {
			fbBad ??= $"{seed}: late {late:yyyy-MM-dd} due {lateDue:u}, not due 5 minutes after {notDue:yyyy-MM-dd}'s time";
		}
	}
	Check("backup: 50 PC names x 4 times, 3 weeks of minute checks with sleeps - each owed day once, one catch-up after a sleep", simBad == null, simBad ?? "");
	Check("backup: the FB checks (past midnight, 'a check while one is being written' is due) hold for 50 PC names", fbBad == null, fbBad ?? "");
}

// ── 1.8.0: market access and the health dot ──
internal static void Block241() {
	string mSamples = Path.Combine(AppContext.BaseDirectory, "samples", "scamwatch");
	string MPage(string name) => File.ReadAllText(Path.Combine(mSamples, name));
	DateTime mT0 = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
	GamerFarm.Modules.AccountHealth.Market? MRead(string name) => GamerFarm.Modules.AccountHealth.ParseMarket(MPage(name), mT0);

	var tip = MRead("market-open-tip.html");
	Check("health: an open market with a warning box at the top and 'purchase' elsewhere on the page reads as open", tip is { Allowed: true }, tip?.ToString() ?? "null");

	var guard = MRead("market-guard.html");
	Check("health: Steam Guard reset or too new reads as that, with the date it ends", guard is { Allowed: false, Why: "guard too new" }
		&& (guard.Until == new DateTime(2026, 10, 24, 8, 0, 0, DateTimeKind.Utc)), guard?.ToString() ?? "null");
	var pass = MRead("market-password.html");
	Check("health: a password reset reads as that, with the date it ends", pass is { Allowed: false, Why: "password reset" }
		&& (pass.Until == new DateTime(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc)), pass?.ToString() ?? "null");
	var buy = MRead("market-purchase.html");
	Check("health: no recent purchase reads as that only when Steam's list says so", buy is { Allowed: false, Why: "no purchase", Until: null }, buy?.ToString() ?? "null");
	var device = MRead("market-blocked.html");
	Check("health: a new device still reads as a new device", device is { Allowed: false, Why: "new device" }, device?.ToString() ?? "null");
	var odd = MRead("market-unknown-reason.html");
	Check("health: a restriction Steam words in a new way is blocked with no guessed reason, even when the page mentions other reasons",
		odd is { Allowed: false, Why: "" }, odd?.ToString() ?? "null");
	var oddFacts = new GamerFarm.Modules.AccountHealth.Facts(12, null, null, odd, null, "", "");
	Check("health: the card says 'reason not given' for it", GamerFarm.Modules.AccountHealth.Line(oddFacts, mT0).ToEnglish() == "market: blocked (reason not given)",
		GamerFarm.Modules.AccountHealth.Line(oddFacts, mT0).ToEnglish());
	var sentence = MRead("market-noaccess-sentence.html");
	Check("health: Steam's 'unable to use the Community Market' sentence alone reads as blocked for good", sentence is { Allowed: false, Why: "banned", Until: null }, sentence?.ToString() ?? "null");

	Check("health: a sign-in page, an error page, an empty read or a non-market page say nothing about the market",
		(MRead("market-login.html") == null) && (MRead("signin.html") == null) && (MRead("market-error.html") == null)
		&& (GamerFarm.Modules.AccountHealth.ParseMarket(null, mT0) == null) && (GamerFarm.Modules.AccountHealth.ParseMarket("", mT0) == null)
		&& (GamerFarm.Modules.AccountHealth.ParseMarket("<html><body>Service Unavailable</body></html>", mT0) == null));

	// Steam's own restriction sentence goes in the debug log once per change, with no account name or long numbers.
	var mbot = new GamerFarm.Core.Bot("mktnote", new GamerFarm.Config.BotConfig { SteamLogin = "fakelogin42" });
	var mhealth = new GamerFarm.Modules.AccountHealth(mbot);
	string named = MPage("market-password.html").Replace("has recently been reset.", "has recently been reset for mktnote (fakelogin42, 76561190000000001).", StringComparison.Ordinal);
	string? note = GamerFarm.Modules.AccountHealth.MarketNote(named, ["mktnote", "fakelogin42"]);
	Check("health: the market note is Steam's own sentence with the account name, login and long numbers taken out",
		note != null && note.Contains("password has recently been reset", StringComparison.Ordinal) && !note.Contains("mktnote", StringComparison.Ordinal)
		&& !note.Contains("fakelogin42", StringComparison.Ordinal) && !note.Contains("76561190000000001", StringComparison.Ordinal), note ?? "null");
	string yearOld = "<ul class=\"market_restrictions\"><li>You must have a valid Steam purchase that is between 7 days and a year old with no recent chargebacks.</li></ul>";
	string? oldNote = GamerFarm.Modules.AccountHealth.MarketNote("<div class=\"market_headertip_container market_headertip_container_warning\">" + yearOld + "</div>", ["fakelogin42"]);
	Check("health: an account called 'old' doesn't turn Steam's 'a year old' into '<account>' - only the login is taken out",
		oldNote != null && oldNote.Contains("a year old", StringComparison.Ordinal), oldNote ?? "null");
	string? wordNote = GamerFarm.Modules.AccountHealth.MarketNote("<ul class=\"market_restrictions\"><li>Reset for fakelogin42 and fakelogin420.</li></ul>", ["fakelogin42"]);
	Check("health: the login is taken out as a whole word only", wordNote != null && wordNote.Contains("fakelogin420", StringComparison.Ordinal)
		&& !wordNote.Contains("fakelogin42 ", StringComparison.Ordinal), wordNote ?? "null");
	Check("health: the market note shows the warning box on an open page too, and nothing on a plain open page",
		GamerFarm.Modules.AccountHealth.MarketNote(MPage("market-open-tip.html"), []) is { } tipNote && tipNote.Contains("Mobile Authenticator", StringComparison.Ordinal)
		&& (GamerFarm.Modules.AccountHealth.MarketNote(MPage("market-open.html"), []) == null));
	long mMark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
	var noteAny = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
	void Note(string page) => mhealth.GetType().GetMethod("NoteMarket", noteAny)!.Invoke(mhealth, [MPage(page)]);
	Note("market-password.html");
	Note("market-password.html");
	Note("market-password.html");
	Note("market-guard.html");
	Note("market-guard.html");
	List<Log.Entry> notes = [.. Log.Recent(500).Where(e => (e.Seq > mMark) && (e.Source == "mktnote") && (e.Level == "DEBUG"))];
	Check("health: the market note is logged once per change", (notes.Count == 2) && notes[0].Text.Contains("password", StringComparison.Ordinal)
		&& notes[1].Text.Contains("Steam Guard", StringComparison.Ordinal), string.Join(" | ", notes.Select(static e => e.Text)));

	// The Health line's dot: a CSS escape that lost its backslash shows as letters ("CF") on every card.
	string mCss = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "style.css"));
	// The 1.8.0 slip turned "\25" into one control character followed by "CF": catch that and a plain bare "CF" / "2022" / "25B6".
	List<string> bareHex = [.. System.Text.RegularExpressions.Regex.Matches(mCss, @"content:\s*[""']([\x00-\x1F]?[0-9A-Fa-f]{2,6}|[^""']*[\x00-\x08\x0B\x0C\x0E-\x1F][^""']*)[""']")
		.Select(static m => System.Text.RegularExpressions.Regex.Replace(m.Value, @"[\x00-\x1F]", static c => $"\\x{(int) c.Value[0]:X2}"))];
	Check("css: no content value is a bare hex code or a control character that lost its backslash", bareHex.Count == 0, string.Join(", ", bareHex));
	Check("css: the Health line starts with a dot", mCss.Contains(".bot-health::before { content: \"\\25CF\"", StringComparison.Ordinal));
}

// ── 1.8.0: live totals - earlier hours and fairer limits ──
internal static async Task Block242Async() {
	const BindingFlags FkS = BindingFlags.Static | BindingFlags.NonPublic;
	string fkRealRoot = GamerFarm.Config.ConfigStore.Root;
	string fkRoot = Path.Combine(Path.GetTempPath(), "nf-live-totals-" + Guid.NewGuid().ToString("N"));
	bool fkWasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	string? fkPingUrl = Environment.GetEnvironmentVariable("GAMERFARM_PING_URL");
	GamerFarm.Config.GlobalConfig fkLiveWas = GamerFarm.Config.Live.Global;
	MethodInfo fkReset = typeof(GamerFarm.Core.FarmTotals).GetMethod("Reset", FkS)!;
	MethodInfo fkHistReload = typeof(GamerFarm.Core.History).GetMethod("Reload", FkS)!;
	FieldInfo fkPast = typeof(GamerFarm.Core.FarmTotals).GetField("PastTotals", FkS)!;
	object? fkPastWas = fkPast.GetValue(null);
	void FkPast(double minutes, int cards, int accounts, int days) => fkPast.SetValue(null, new Func<(double, int, int, int)>(() => (minutes, cards, accounts, days)));

	try {
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", null);
		GamerFarm.Config.ConfigStore.UseRoot(fkRoot);
		string fkState = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "farm-totals.json");
		string fkHistDir = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "history");
		Directory.CreateDirectory(fkHistDir);
		GamerFarm.Config.GlobalConfig fkShare = new(), fkShareOff = new() { ShareFarmTotals = false };
		DateTime fk0 = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
		void FkFresh() {
			fkReset.Invoke(null, null);
			if (File.Exists(fkState)) File.Delete(fkState);
			if (Directory.Exists(fkState)) Directory.Delete(fkState);
		}

		// The history from before: per account per day, game-minutes (every running game) and cards.
		fkHistReload.Invoke(null, null);
		(double Minutes, int Cards, int Accounts, int Days) fkP0 = GamerFarm.Core.History.Past();
		DateTime fkToday = DateTime.Now.Date;
		void FkDay(DateTime day, string bot, double minutes, Dictionary<string, double> games, int cards) {
			string file = Path.Combine(fkHistDir, day.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) + ".json");
			Dictionary<string, Dictionary<string, object>> month = File.Exists(file)
				? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, object>>>(File.ReadAllText(file))!
				: [];
			month[day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)] = new() { [bot] = new Dictionary<string, object> { ["Minutes"] = minutes, ["Games"] = games, ["Cards"] = cards } };
			File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(month));
		}
		FkDay(fkToday.AddDays(-300), "fk-hist-a", 120, new() { ["730"] = 120, ["440"] = 60 }, 3);   // 3 game-hours: 2 games
		FkDay(fkToday.AddDays(-5), "fk-hist-b", 90, [], 2);                                           // an older day: clock time only
		FkDay(fkToday.AddDays(-3), "fk-hist-c", 600, new() { ["10"] = 99999 }, 99999);                // more than a day can hold
		fkHistReload.Invoke(null, null);
		(double Minutes, int Cards, int Accounts, int Days) fkP1 = GamerFarm.Core.History.Past();
		Check("catch-up: the history adds up game-hours (every running game), clock time for a day without games, and cards",
			(Math.Abs((fkP1.Minutes - fkP0.Minutes) - (180 + 90 + (32 * 24 * 60))) < 1e-6) && (fkP1.Cards - fkP0.Cards == 3 + 2 + (64 * 24)),
			$"{fkP0} -> {fkP1}");
		Check("catch-up: each account's day is capped to 32 games for 24 hours and 1536 cards", GamerFarm.Core.FarmTotals.MaxMinutesPerAccountDay == 32 * 24 * 60
			&& GamerFarm.Core.FarmTotals.MaxCardsPerAccountDay == 1536);
		Check("catch-up: with how many accounts, and how many days from the first to today", (fkP1.Accounts - fkP0.Accounts == 3) && (fkP1.Days == 301), $"{fkP1}");

		// Counting starts: the history so far becomes the catch-up, frozen.
		fkPast.SetValue(null, fkPastWas);
		FkFresh();
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0);
		GamerFarm.Core.FarmTotals.CatchUp? fkOld = GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0);
		Check("catch-up: made from the history the moment counting starts (game-hours to a tenth, cards, accounts, days)",
			fkOld is { } o1 && (o1.Hours == Math.Floor(fkP1.Minutes / 6) / 10) && (o1.Cards == fkP1.Cards) && (o1.Accounts == fkP1.Accounts) && (o1.Days == 301)
			&& GamerFarm.Core.FarmTotals.IsBatchName(o1.B), $"{fkOld}");
		Check("catch-up: on disk before it's sent", File.Exists(fkState) && File.ReadAllText(fkState).Contains(fkOld!.B, StringComparison.Ordinal));
		GamerFarm.Config.Live.Global = fkShare;
		GamerFarm.Core.History.AddPlay("fk-hist-a", 2, [730, 440]);
		Check("catch-up: what's played after it is counted fresh, the catch-up stays exactly as it was",
			(GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0) == fkOld) && (Math.Abs(GamerFarm.Core.FarmTotals.Unsent().FreshHours - (4 / 60.0)) < 1e-9));

		// The tick that starts counting is already in the history: it's in the catch-up, not counted fresh too.
		FkFresh();
		(double Minutes, int Cards, int Accounts, int Days) fkBefore = GamerFarm.Core.History.Past();
		GamerFarm.Core.History.AddPlay("fk-hist-a", 3, [730, 440]);
		GamerFarm.Core.FarmTotals.CatchUp? fkTick = GamerFarm.Core.FarmTotals.OldForPing(fkShare, DateTime.UtcNow);
		Check("no overlap: a playtime tick that starts counting goes in the catch-up (6 game-minutes) and not in the fresh count",
			(fkTick?.Hours == Math.Floor((fkBefore.Minutes + 6) / 6) / 10) && (GamerFarm.Core.FarmTotals.Unsent().FreshHours == 0), $"{fkTick} {GamerFarm.Core.FarmTotals.Unsent()}");
		FkFresh();
		fkBefore = GamerFarm.Core.History.Past();
		GamerFarm.Core.History.Record(GamerFarm.Stats.KindCard, "fk-hist-b", DateTime.UtcNow);
		Check("no overlap: a card drop that starts counting goes in the catch-up and not in the fresh count",
			(GamerFarm.Core.FarmTotals.OldForPing(fkShare, DateTime.UtcNow)?.Cards == fkBefore.Cards + 1) && (GamerFarm.Core.FarmTotals.Unsent().FreshCards == 0));
		GamerFarm.Core.History.Record(GamerFarm.Stats.KindCard, "fk-hist-b", DateTime.UtcNow);
		Check("no overlap: the next card is fresh, the catch-up unchanged",
			(GamerFarm.Core.FarmTotals.OldForPing(fkShare, DateTime.UtcNow)?.Cards == fkBefore.Cards + 1) && (GamerFarm.Core.FarmTotals.Unsent().FreshCards == 1));
		GamerFarm.Config.Live.Global = fkLiveWas;

		// The batches only ever hold what came after: the catch-up and a batch never share an hour.
		FkPast(600, 4, 1, 2);
		FkFresh();
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0);
		GamerFarm.Core.FarmTotals.NotePlay(fkShare, 60, 2, fk0.AddHours(1));
		GamerFarm.Core.FarmTotals.Batch? fkB = GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0.AddHours(6));
		Check("no overlap: the catch-up is the 10 hours from before, the first batch only the 2 game-hours after",
			(GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0.AddHours(6)) is { Hours: 10.0, Cards: 4 }) && (fkB is { Hours: 2.0, Cards: 0 }), $"{fkB}");

		// Capped to what's physically possible.
		FkPast(1e12, int.MaxValue, 2, 3);
		FkFresh();
		Check("catch-up: capped to days × accounts × 32 games × 24 hours, and 1536 cards per account-day (2 accounts, 3 days)",
			GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0) is { Hours: 2.0 * 3 * 32 * 24, Cards: 2 * 3 * 1536 }, $"{GamerFarm.Core.FarmTotals.UnsentOld()}");
		FkPast(1e15, int.MaxValue, 5000, 9999);
		FkFresh();
		Check("catch-up: at most 1000 accounts and 401 days whatever the history says",
			GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0) is { Hours: 1000.0 * 401 * 32 * 24, Accounts: 1000, Days: 401 }, $"{GamerFarm.Core.FarmTotals.UnsentOld()}");
		FkPast(double.NaN, -5, 3, 3);
		FkFresh();
		Check("catch-up: nonsense from the history makes none", (GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0) == null) && (GamerFarm.Core.FarmTotals.UnsentOld().LiveSince == fk0));

		// Nothing from before: none - and never one later.
		FkPast(0, 0, 0, 0);
		FkFresh();
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0);
		FkPast(600, 4, 1, 2);
		fkReset.Invoke(null, null);
		Check("catch-up: an empty history makes none, and none is made later (counting already started)",
			(GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0.AddDays(1)) == null) && (GamerFarm.Core.FarmTotals.UnsentOld().LiveSince == fk0));

		// Sharing off: nothing made, nothing sent.
		FkPast(600, 4, 1, 2);
		FkFresh();
		GamerFarm.Core.FarmTotals.NotePlay(fkShareOff, 60, 1, fk0);
		GamerFarm.Core.FarmTotals.ForPing(fkShareOff, 1, fk0);
		Check("sharing off: no catch-up is made or sent", (GamerFarm.Core.FarmTotals.OldForPing(fkShareOff, fk0) == null) && (GamerFarm.Core.FarmTotals.UnsentOld() is { Old: null, LiveSince: null }));
		FakePing fkOffSite = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"users":5,"accounts":9}""") }));
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(fkOffSite)) {
			await GamerFarm.Core.UserCount.PingAsync(http, fkShareOff);
		}
		Check("sharing off: the ping goes as the plain four fields, no \"old\"", (fkOffSite.Calls == 1) && !fkOffSite.Body.Contains("\"old\"", StringComparison.Ordinal)
			&& (GamerFarm.Core.FarmTotals.UnsentOld().LiveSince == null), fkOffSite.Body);
		GamerFarm.Core.FarmTotals.CatchUp? fkOn = GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0.AddHours(1));
		Check("sharing switched on: the catch-up is made then", fkOn is { Hours: 10.0, Cards: 4 });
		GamerFarm.Core.FarmTotals.ForPing(fkShareOff, 1, fk0.AddHours(2));
		Check("sharing switched off again: the catch-up isn't sent, but kept", (GamerFarm.Core.FarmTotals.OldForPing(fkShareOff, fk0.AddHours(2)) == null)
			&& (GamerFarm.Core.FarmTotals.UnsentOld().Old == fkOn));
		Check("...and back on: the same one (same name) goes", GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0.AddHours(3)) == fkOn);

		// Can't save it: not sent (it could go again under another name after a restart).
		FkFresh();
		Directory.CreateDirectory(fkState);
		Check("catch-up: one that can't be saved isn't sent", GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0) == null && GamerFarm.Core.FarmTotals.UnsentOld().Old != null);
		Directory.Delete(fkState);
		Check("...and goes once it is", GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0) is { Hours: 10.0 } && File.Exists(fkState));

		// A file from a build before the catch-up (no "LiveSince"): what it held is in the history, so in the catch-up.
		FkFresh();
		File.WriteAllText(fkState, """{"FreshMinutes":600,"FreshCards":5,"FreshSince":"2026-10-11T06:00:00Z","Pending":{"B":"0123456789abcdef","Hours":3,"Cards":1,"Made":"2026-10-11T06:00:00Z"}}""");
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0);
		Check("an older file: its waiting batch and fresh count give way to the catch-up (they're in the history it's made from)",
			(GamerFarm.Core.FarmTotals.Unsent() is { FreshHours: 0, FreshCards: 0, Waiting: null }) && (GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0) is { Hours: 10.0, Cards: 4 }));

		// Through the ping: resent (same name) until gamer.mom says "gotold", then never again.
		FkFresh();
		FakePing fkOldSite = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"users":5,"accounts":9}""") }));
		List<string?> fkSentNames = [];
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(fkOldSite)) {
			for (int i = 0; i < 2; i++) {
				await GamerFarm.Core.UserCount.PingAsync(http, fkShare);
				using System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse(fkOldSite.Body);
				fkSentNames.Add(d.RootElement.TryGetProperty("old", out System.Text.Json.JsonElement oe) ? oe.GetProperty("b").GetString() : null);
			}
			fkReset.Invoke(null, null);
			await GamerFarm.Core.UserCount.PingAsync(http, fkShare);
			using System.Text.Json.JsonDocument d2 = System.Text.Json.JsonDocument.Parse(fkOldSite.Body);
			fkSentNames.Add(d2.RootElement.TryGetProperty("old", out System.Text.Json.JsonElement oe2) ? oe2.GetProperty("b").GetString() : null);
		}
		Check("catch-up: an old gamer.mom (no \"gotold\") gets the same one with every ping, after a restart too",
			(fkSentNames.Count == 3) && (fkSentNames[0] != null) && fkSentNames.All(n => n == fkSentNames[0]), string.Join(",", fkSentNames));
		FakePing fkBatchOnly = new(async (req, ct) => {
			using System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
			string old = d.RootElement.GetProperty("old").GetProperty("b").GetString()!;
			return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent($$"""{"users":5,"accounts":9,"got":"{{old}}"}""") };
		});
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(fkBatchOnly)) {
			await GamerFarm.Core.UserCount.PingAsync(http, fkShare);
		}
		Check("catch-up: a \"got\" (the batches' answer) with its name doesn't end it - only \"gotold\" does", GamerFarm.Core.FarmTotals.UnsentOld().Old?.B == fkSentNames[0]);
		FakePing fkNewSite = new(async (req, ct) => {
			using System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
			string old = d.RootElement.TryGetProperty("old", out System.Text.Json.JsonElement oe) ? $",\"gotold\":\"{oe.GetProperty("b").GetString()}\"" : "";
			return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"users\":5,\"accounts\":9" + old + "}") };
		});
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(fkNewSite)) {
			await GamerFarm.Core.UserCount.PingAsync(http, fkShare);
			Check("catch-up: \"gotold\" ends it", fkNewSite.Body.Contains("\"old\":", StringComparison.Ordinal) && (GamerFarm.Core.FarmTotals.UnsentOld().Old == null));
			await GamerFarm.Core.UserCount.PingAsync(http, fkShare);
			Check("catch-up: sent once - the next ping has no \"old\"", !fkNewSite.Body.Contains("\"old\"", StringComparison.Ordinal), fkNewSite.Body);
			fkReset.Invoke(null, null);
			await GamerFarm.Core.UserCount.PingAsync(http, fkShare);
			Check("catch-up: ...and none after a restart either", !fkNewSite.Body.Contains("\"old\"", StringComparison.Ordinal) && (GamerFarm.Core.FarmTotals.UnsentOld().LiveSince != null));
		}

		// The body: "old" is a field of its own; the batch's h/c/b stay as they were.
		GamerFarm.Core.FarmTotals.Batch fkBig = new("0123456789abcdef", 32000.5, 64000, fk0);
		GamerFarm.Core.FarmTotals.CatchUp fkBigOld = new("fedcba9876543210", 1000.0 * 401 * 32 * 24, int.MaxValue, 1000, 401, fk0);
		using (System.Text.Json.JsonDocument both = System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(1000, fkBig, fkBigOld)),
			onlyOld = System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(3, null, fkBigOld))) {
			Check("body: a batch and the catch-up - h/c/b as before, plus \"old\" {h, c, b, n, d}",
				both.RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(["id", "v", "os", "a", "h", "c", "b", "old"])
				&& both.RootElement.GetProperty("old").EnumerateObject().Select(p => p.Name).SequenceEqual(["h", "c", "b", "n", "d"])
				&& (both.RootElement.GetProperty("old").GetProperty("h").GetDouble() == 1000.0 * 401 * 32 * 24)
				&& (both.RootElement.GetProperty("old").GetProperty("b").GetString() == "fedcba9876543210")
				&& (both.RootElement.GetProperty("b").GetString() == "0123456789abcdef"));
			Check("body: the catch-up alone - the four fields plus \"old\"", onlyOld.RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(["id", "v", "os", "a", "old"]));
		}
		Check("body: the biggest one is well under gamer.mom's 512-byte limit", System.Text.Encoding.UTF8.GetByteCount(GamerFarm.Core.UserCount.Body(1000, fkBig, fkBigOld)) < 300,
			GamerFarm.Core.UserCount.Body(1000, fkBig, fkBigOld));
		Check("body: no catch-up and no batch - still the plain four fields", System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(3, null, null)).RootElement
			.EnumerateObject().Select(p => p.Name).SequenceEqual(["id", "v", "os", "a"]));
		Check("\"gotold\" is read only from a 200, only a name", GamerFarm.Core.UserCount.ParseGotOld(System.Net.HttpStatusCode.OK, """{"gotold":"0123456789abcdef"}""") == "0123456789abcdef"
			&& GamerFarm.Core.UserCount.ParseGotOld(System.Net.HttpStatusCode.OK, """{"got":"0123456789abcdef"}""") == null
			&& GamerFarm.Core.UserCount.ParseGotOld(System.Net.HttpStatusCode.OK, """{"gotold":"xyz"}""") == null
			&& GamerFarm.Core.UserCount.ParseGotOld(System.Net.HttpStatusCode.BadRequest, """{"gotold":"0123456789abcdef"}""") == null
			&& GamerFarm.Core.UserCount.ParseGotOld(System.Net.HttpStatusCode.OK, "nope") == null);

		// A batch says the time it covers and the accounts it's from: gamer.mom caps it by those, not by how many are
		// signed in when it arrives or how long since it last heard.
		FkPast(0, 0, 0, 0);
		FkFresh();
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 3, fk0);
		GamerFarm.Core.FarmTotals.NotePlay(fkShare, 60, 2, fk0.AddHours(1));
		GamerFarm.Core.FarmTotals.Batch? fkSpan = GamerFarm.Core.FarmTotals.ForPing(fkShare, 3, fk0.AddHours(6));
		Check("batch span: a batch knows when the time it covers began and how many accounts this copy has",
			fkSpan is { Hours: 2.0 } && (fkSpan.Start == fk0) && (fkSpan.Made == fk0.AddHours(6)) && (fkSpan.Accounts == 3), $"{fkSpan}");
		fkReset.Invoke(null, null);
		Check("batch span: both are kept on disk with the waiting batch (after a restart it's the same batch)", GamerFarm.Core.FarmTotals.ForPing(fkShare, 0, fk0.AddHours(7)) == fkSpan);
		using (System.Text.Json.JsonDocument sp = System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(0, fkSpan, null, fk0.AddDays(3)))) {
			Check("batch span: the ping sends s (seconds since it began), e (seconds since it was made) and n (accounts) - counted back from now, so a wrong clock doesn't matter",
				sp.RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(["id", "v", "os", "a", "h", "c", "b", "s", "e", "n"])
				&& (sp.RootElement.GetProperty("s").GetInt64() == 3 * 86400) && (sp.RootElement.GetProperty("e").GetInt64() == (3 * 86400) - (6 * 3600))
				&& (sp.RootElement.GetProperty("n").GetInt32() == 3) && (sp.RootElement.GetProperty("a").GetInt32() == 0), sp.RootElement.ToString());
		}
		FkFresh();
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 0, fk0);
		GamerFarm.Core.FarmTotals.NotePlay(fkShare, 60, 1, fk0.AddHours(1));
		Check("batch span: no accounts yet still counts as one (the cap is never 0)", GamerFarm.Core.FarmTotals.ForPing(fkShare, 0, fk0.AddHours(6)) is { Accounts: 1 });
		FkFresh();
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 5000, fk0);
		GamerFarm.Core.FarmTotals.NotePlay(fkShare, 60, 1, fk0.AddHours(1));
		Check("batch span: at most 1000 accounts", GamerFarm.Core.FarmTotals.ForPing(fkShare, 5000, fk0.AddHours(6)) is { Accounts: 1000 });
		Check("batch span: a batch saved by a build before this goes as it did - no s/e/n",
			!GamerFarm.Core.UserCount.Body(1, new GamerFarm.Core.FarmTotals.Batch("0123456789abcdef", 1, 0, fk0), null).Contains("\"s\"", StringComparison.Ordinal));
		GamerFarm.Core.FarmTotals.Batch fkBigSpan = new("0123456789abcdef", 32000.5, 64000, fk0, fk0.AddDays(-400), 1000);
		Check("batch span: the biggest body, with a catch-up, is still well under gamer.mom's 512 bytes",
			System.Text.Encoding.UTF8.GetByteCount(GamerFarm.Core.UserCount.Body(1000, fkBigSpan, fkBigOld, fk0.AddDays(7))) < 300, GamerFarm.Core.UserCount.Body(1000, fkBigSpan, fkBigOld, fk0.AddDays(7)));

		// The file can't be read just now (another program has it open, a slow disk): try again later - nothing starts,
		// nothing is made or saved over it.
		FieldInfo fkRead = typeof(GamerFarm.Core.FarmTotals).GetField("ReadFile", FkS)!;
		object? fkReadWas = fkRead.GetValue(null);
		void FkReadFails(bool fails) => fkRead.SetValue(null, fails ? new Func<string, string>(static _ => throw new IOException("in use")) : fkReadWas);
		FkPast(600, 4, 1, 2);
		FkFresh();
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0);
		GamerFarm.Core.FarmTotals.NotePlay(fkShare, 60, 1, fk0.AddHours(1));
		GamerFarm.Core.FarmTotals.Batch? fkKept = GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0.AddHours(6));
		string fkKeptOld = GamerFarm.Core.FarmTotals.UnsentOld().Old!.B;
		string fkGood = File.ReadAllText(fkState);
		fkReset.Invoke(null, null);
		FkReadFails(true);
		try {
			GamerFarm.Core.FarmTotals.NotePlay(fkShare, 60, 1, fk0.AddHours(7));
			GamerFarm.Core.FarmTotals.NoteCard(fkShare, fk0.AddHours(7));
			Check("can't read the file: no batch and no catch-up go", (GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0.AddHours(8)) == null)
				&& (GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0.AddHours(8)) == null));
			Check("can't read the file: nothing is saved over it", File.ReadAllText(fkState) == fkGood);
		} finally {
			FkReadFails(false);
		}
		Check("...and once it can be read: the same batch and the same catch-up, when counting started unchanged",
			(GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0.AddHours(9)) == fkKept) && (GamerFarm.Core.FarmTotals.UnsentOld() is { LiveSince: { } ls } u8 && (ls == fk0) && (u8.Old?.B == fkKeptOld)));
		string fkGood2 = File.ReadAllText(fkState);
		fkReset.Invoke(null, null);
		FkReadFails(true);
		try {
			GamerFarm.Core.FarmTotals.NotePlay(fkShare, 60, 1, fk0.AddHours(10));
			GamerFarm.Core.FarmTotals.Save();
			Check("can't read the file: saving on the way out doesn't write over it either", (File.ReadAllText(fkState) == fkGood2) && fkGood2.Contains(fkKept!.B, StringComparison.Ordinal));
		} finally {
			FkReadFails(false);
		}

		// A broken file (not ours, half a file): kept aside, and counting goes on from now with no catch-up - one may have
		// gone already, and a second would count the history twice.
		foreach (string fkJunk in new[] { "{not json", "null", "" }) {
			FkFresh();
			if (File.Exists(fkState + ".broken")) File.Delete(fkState + ".broken");
			File.WriteAllText(fkState, fkJunk);
			GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0);
			Check($"broken file ({(fkJunk.Length == 0 ? "empty" : fkJunk)}): kept aside as .broken, no catch-up made, counting started now",
				File.Exists(fkState + ".broken") && (File.ReadAllText(fkState + ".broken") == fkJunk) && (GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0) == null)
				&& (GamerFarm.Core.FarmTotals.UnsentOld().LiveSince == fk0) && File.ReadAllText(fkState).Contains("LiveSince", StringComparison.Ordinal));
			fkReset.Invoke(null, null);
			Check($"broken file ({(fkJunk.Length == 0 ? "empty" : fkJunk)}): none made after a restart either", (GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0.AddDays(1)) == null)
				&& (GamerFarm.Core.FarmTotals.UnsentOld().LiveSince == fk0));
		}
		FkFresh();
		if (File.Exists(fkState + ".broken")) File.Delete(fkState + ".broken");
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0);
		Check("no file at all is still \"not started\": the catch-up is made", GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0) is { Hours: 10.0, Cards: 4 });

		// Restoring a backup: its history is the install's that made it - never in this install's catch-up.
		string? FkBackupKind(string rel) => (string?) typeof(GamerFarm.Core.Backup).GetMethod("Kind", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(null, [rel]);
		Check("restore: what's waiting to be sent, the install's number and the restore's mark never go in a backup",
			(FkBackupKind("state/farm-totals.json") == null) && (FkBackupKind("state/install-id.txt") == null) && (FkBackupKind("state/farm-totals.restored") == null)
			&& (FkBackupKind("state/farm-totals.json.broken") == null) && (FkBackupKind("state/history/2026-10.json") == "history"));
		FkPast(600, 4, 1, 2);   // what the history adds up to - restored or not, it's what a catch-up would be made of
		byte[] fkZip = GamerFarm.Core.Backup.Create();
		byte[] fkLockedZip = GamerFarm.Core.LockedBackup.Open(GamerFarm.Core.LockedBackup.Lock(
			GamerFarm.Core.LockedBackup.Pack(new GamerFarm.Core.LockedBackup.Parts(true, true, true, true, false)).Zip, "fl-backup-password-1", rounds: 100_000), "fl-backup-password-1").Zip!;
		Check("restore: the backups made here carry the history", GamerFarm.Core.Backup.Inspect(fkZip).Files.Any(f => f.StartsWith("state/history/", StringComparison.Ordinal))
			&& GamerFarm.Core.Backup.Inspect(fkLockedZip).Files.Any(f => f.StartsWith("state/history/", StringComparison.Ordinal)));
		foreach ((string how, byte[] bytes) in new[] { ("a backup zip", fkZip), ("a locked backup", fkLockedZip) }) {
			// Before this install's first ping: counting starts at the restore, with no catch-up - and none ever after.
			string newPc = Path.Combine(fkRoot, "newpc-" + Guid.NewGuid().ToString("N"));
			GamerFarm.Config.ConfigStore.UseRoot(newPc);
			fkReset.Invoke(null, null);
			GamerFarm.Core.BotManager fkMgr = new(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
			DateTime fkBefore1 = DateTime.UtcNow;
			string fkSaid = await GamerFarm.Core.Backup.RestoreAsync(fkMgr, bytes);
			FakePing fkAfterRestore = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"users":5,"accounts":9}""") }));
			using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(fkAfterRestore)) {
				await GamerFarm.Core.UserCount.PingAsync(http, fkShare);
			}
			Check($"restore ({how}) before the first ping: counting starts at the restore, the first ping carries no catch-up",
				fkSaid.StartsWith("Restored", StringComparison.Ordinal) && (fkAfterRestore.Calls == 1) && !fkAfterRestore.Body.Contains("\"old\"", StringComparison.Ordinal)
				&& (GamerFarm.Core.FarmTotals.UnsentOld() is { Old: null, LiveSince: { } since } && (since >= fkBefore1)), $"{fkSaid} {fkAfterRestore.Body}");
			fkReset.Invoke(null, null);
			Check($"restore ({how}) before the first ping: none after a restart either, and the mark is gone",
				(GamerFarm.Core.FarmTotals.OldForPing(fkShare, DateTime.UtcNow) == null) && !File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "farm-totals.restored")));

			// After the first ping: counting had started and the catch-up (this install's own history) is waiting - left as it is.
			string usedPc = Path.Combine(fkRoot, "usedpc-" + Guid.NewGuid().ToString("N"));
			GamerFarm.Config.ConfigStore.UseRoot(usedPc);
			fkReset.Invoke(null, null);
			GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0);
			GamerFarm.Core.FarmTotals.CatchUp? fkOwn = GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0);
			GamerFarm.Core.BotManager fkMgr2 = new(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
			await GamerFarm.Core.Backup.RestoreAsync(fkMgr2, bytes);
			fkReset.Invoke(null, null);
			Check($"restore ({how}) after the first ping: when counting started and the catch-up waiting stay exactly as they were",
				(fkOwn != null) && (GamerFarm.Core.FarmTotals.UnsentOld() is { LiveSince: { } st2 } u2 && (st2 == fk0) && (u2.Old == fkOwn)));
		}

		// The file can't be read at the moment of the restore: the mark on disk settles it the next time it can - after a
		// restart too.
		string fkBusyPc = Path.Combine(fkRoot, "busypc-" + Guid.NewGuid().ToString("N"));
		GamerFarm.Config.ConfigStore.UseRoot(fkBusyPc);
		Directory.CreateDirectory(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state"));
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "farm-totals.json"), """{"FreshMinutes":0,"FreshCards":0,"FreshSince":"2026-10-11T06:00:00Z"}""");
		fkReset.Invoke(null, null);
		FkReadFails(true);
		try {
			GamerFarm.Core.FarmTotals.Restoring(fk0);
		} finally {
			FkReadFails(false);
		}
		fkReset.Invoke(null, null);   // a restart in between: only the mark on disk is left
		GamerFarm.Core.FarmTotals.ForPing(fkShare, 1, fk0.AddHours(1));
		Check("restore while the file couldn't be read: settled the next time it can, after a restart too - no catch-up",
			(GamerFarm.Core.FarmTotals.OldForPing(fkShare, fk0.AddHours(1)) == null) && (GamerFarm.Core.FarmTotals.UnsentOld().LiveSince == fk0.AddHours(1))
			&& !File.Exists(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "farm-totals.restored")));
		GamerFarm.Config.ConfigStore.UseRoot(fkRoot);
		fkReset.Invoke(null, null);

		// The setting and the docs say it.
		Check("setting: Share my hours and cards totals says the history from before goes once",
			GamerFarm.Config.Settings.FindGlobal("ShareFarmTotals")!.Tooltip.Contains("once", StringComparison.Ordinal)
			&& GamerFarm.Config.Settings.FindGlobal("ShareFarmTotals")!.Tooltip.Contains("history", StringComparison.Ordinal));
		string fkDocs = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs");
		Check("docs: the privacy note and the settings page mention the one-time catch-up from the history",
			File.ReadAllText(Path.Combine(fkDocs, "safety-and-faq.md")).Contains("history", StringComparison.Ordinal)
			&& File.ReadAllText(Path.Combine(fkDocs, "safety-and-faq.md")).Contains("once", StringComparison.Ordinal)
			&& File.ReadAllText(Path.Combine(fkDocs, "settings.md")).Contains("once, the totals already in its history", StringComparison.Ordinal));
	} finally {
		GamerFarm.Config.Live.Global = fkLiveWas;
		GamerFarm.Core.UserCount.Forget();
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", fkPingUrl);
		fkPast.SetValue(null, fkPastWas);
		GamerFarm.Config.ConfigStore.UseRoot(fkRealRoot);
		fkReset.Invoke(null, null);
		fkHistReload.Invoke(null, null);
		GamerFarm.Log.Suppressed = fkWasSuppressed;

		TestTemp.Gone(fkRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: market prices in the wallet's own currency ──────────────────────────────────────────────
internal static async Task Block243Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string mcRoot = Path.Combine(Path.GetTempPath(), "nf-wallet-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(mcRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(mcRoot);
	bool wasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	GamerFarm.Config.GlobalConfig liveWas = GamerFarm.Config.Live.Global;
	var mcHeard = new List<string>();
	Action<GamerFarm.Topic, string, string> mcOnHeard = (_, _, text) => { lock (mcHeard) { mcHeard.Add(text); } };
	GamerFarm.Log.Published += mcOnHeard;
	var mcBotsMade = new List<GamerFarm.Core.Bot>();

	try {
		string mcRepo = AppContext.BaseDirectory;
		while (!Directory.Exists(Path.Combine(mcRepo, "src", "GamerFarm")) && (Path.GetDirectoryName(mcRepo.TrimEnd(Path.DirectorySeparatorChar)) is { } mcUp)) {
			mcRepo = mcUp;
		}
		string mcSamples = Path.Combine(AppContext.BaseDirectory, "samples", "market-currency");
		string Sample(string name) => File.ReadAllText(Path.Combine(mcSamples, name));
		DateTime mcNow = DateTime.UtcNow;
		const int Cad = 20, Eur = 3;
		const string Shine = "444410-The shine through darkness";
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		GamerFarm.Modules.PointsLedger.ForgetLoaded();

		// ── the search answers in US dollars whatever is asked: only ever a shortlist
		var mcAsked = new List<string>();
		GamerFarm.Core.SparePrices.Get = (path, _) => { lock (mcAsked) mcAsked.Add(path); return Task.FromResult<(string?, bool)>((Sample("search-asked-eur-answers-usd.json"), true)); };
		var shineItem = new GamerFarm.Core.SpareItem(5001, 444410, GamerFarm.Core.SpareKind.Card, Shine, "The shine through darkness", true, true, 1, 2, 0);
		bool shortlisted = await GamerFarm.Core.SparePrices.PriceGameAsync(444410, CancellationToken.None);
		Check("wallet currency: a saved search asked for euros answers \"$0.39\" - read only as a US-dollar shortlist, never as euros or Canadian dollars",
			shortlisted && mcAsked.All(static a => !a.Contains("currency=", StringComparison.Ordinal)) && (GamerFarm.Core.SparePrices.ShortlistCents(shineItem) == 39)
			&& (GamerFarm.Core.SparePrices.Of(shineItem, Cad) == null) && (GamerFarm.Core.SparePrices.Of(shineItem, Eur) == null), string.Join(" ", mcAsked));
		var shortOnly = GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
			Items = [shineItem, shineItem with { AssetId = 5002 }], Badges = new GamerFarm.Core.SpareBadges(new Dictionary<uint, int> { [444410] = 5 }, []),
			Rules = new GamerFarm.Core.SpareRules { On = true, Action = 2, NewDays = 0 }, Received = _ => mcNow.AddDays(-30),
			Price = i => GamerFarm.Core.SparePrices.Of(i, Cad), Currency = Cad, Now = mcNow });
		Check("wallet currency: the US-dollar shortlist on its own is never read as a price in Canadian dollars - only at a rate learned from the market",
			(shortOnly.Actions.Count == 0) && (shortOnly.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 1));

		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketCurrency = Cad };
		var cadAsk = GamerFarm.PriceBook.NextAsk([(753u, "444410-The Maze"), (753u, Shine)]);
		bool cadSearch = (cadAsk.Search != null) && GamerFarm.PriceBook.SearchesFit;
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { MarketCurrency = 1 };
		var usdAsk = GamerFarm.PriceBook.NextAsk([(753u, "444410-The Maze"), (753u, Shine)]);
		GamerFarm.Config.Live.Global = liveWas;
		Check("inventory value: in Canadian dollars search pages save requests too - their dollars turned into the book's currency at the rate - as in US dollars",
			cadSearch && (usdAsk.Search != null), $"{cadAsk.Search} | {usdAsk.Search}");
		string mcLevel = File.ReadAllText(Path.Combine(mcRepo, "src", "GamerFarm", "Core", "LevelPlanner.cs"));
		Check("level planner: its card set prices are asked for and shown as US dollars - never labelled as another currency",
			mcLevel.Contains("const int cur = UsDollar;", StringComparison.Ordinal) && mcLevel.Contains("\"US$\" + (cents / 100m)", StringComparison.Ordinal)
			&& !mcLevel.Contains("Live.Global.MarketCurrency", StringComparison.Ordinal));

		// ── priceoverview: text in the currency asked for, every format
		GamerFarm.Core.MarketQuote? Q(string json, int currency) => GamerFarm.Core.MarketQuotes.Parse(json, Shine, currency, mcNow);
		Check("priceoverview: \"CDN$ 0.57\" / \"CDN$ 0.58\" is 57 and 58 cents Canadian, 16 sold", Q(Sample("priceoverview-cad.json"), Cad) is { Lowest: 57, Median: 58, Sales: 16, Currency: Cad });
		Check("priceoverview: euros with a comma - \"0,36€\" is 36 cents", Q(Sample("priceoverview-eur.json"), Eur) is { Lowest: 36, Median: 36 });
		Check("priceoverview: \"0,57€\", \"¥ 12\" (no decimals: 1200 hundredths), \"R$ 1,23\", \"1,--€\"",
			(GamerFarm.Core.MarketQuotes.Cents("0,57€", Eur) == 57) && (GamerFarm.Core.MarketQuotes.Cents("¥ 12", 8) == 1200) && (GamerFarm.Core.MarketQuotes.Cents("R$ 1,23", 7) == 123)
			&& (GamerFarm.Core.MarketQuotes.Cents("1,--€", Eur) == 100) && (GamerFarm.Core.MarketQuotes.Cents("¥ 1,234", 8) == 123400));
		Check("priceoverview: a sold count with a thousands separator (\"4,470\")", Q(Sample("priceoverview-sack-cad.json"), Cad) is { Lowest: 93, Sales: 4470 });
		Check("priceoverview: nothing on the market is a quote with no prices; an answer that isn't one, or a price it can't read for certain, is no quote",
			(Q("{\"success\":false}", Cad) is { Lowest: null, Median: null }) && (Q("<html>", Cad) == null) && (Q("{\"success\":true,\"lowest_price\":\"--\"}", Cad) == null)
			&& (GamerFarm.Core.MarketQuotes.Cents("0.570 KD", 38) == null));

		// ── the listing price: a cent under the real price
		int? For(int lowest, int? median, int sales, int strategy = 0) => GamerFarm.Core.ListingPrice.For(new GamerFarm.Core.MarketPrice(lowest, mcNow, median, sales), strategy, 50).Cents;
		Check("listing price: the live case - cheapest CDN$ 0.57, sold for 0.58 - lists at 0.57, never the 0.38 the dollar search gave", For(57, 58, 16) == 57);
		Check("listing price: one listing dumped at 0.10 while it sells for 0.30 is ignored - lists at 0.29", For(10, 30, 5) == 29);
		Check("listing price: the cheapest listing above the median sets it - a cent under the cheapest", (For(40, 30, 5) == 39) && (For(40, 30, 5, strategy: 2) == 39));
		Check("listing price: the median choice - the median when it's above the cheapest; no median is kept, never the cheapest instead",
			(For(30, 40, 5, strategy: 2) == 40) && (For(30, null, 0, strategy: 2) == null));
		Check("listing price: no sale lately, nobody selling, or a dump with a single sale against it - kept, never a guess",
			(For(30, null, 0) == null) && (For(0, 30, 5) == null) && (For(10, 30, 1) == null) && (For(30, 30, 0) == null) && (For(0, 30, 5, strategy: 3) == null));
		Check("listing price: never under the highest buy order - every choice is at least a cent under the cheapest listing, which a buy order is always under",
			new[] { 0, 1, 2 }.All(st => For(57, 58, 16, st) is >= 56) && (For(4, 4, 3) == 3) && (For(3, 3, 3) == 3));
		Check("listing price: \"a cent under the real price\" is the default, the same as the cheapest and the median are still there",
			(GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()).SellPrice == 0) && (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareSellPrice = 2 }).SellPrice == 2)
			&& (GamerFarm.Config.Settings.FindBot("SpareSellPrice")!.Choices == "0 a cent under the real price | 1 the same as the cheapest | 2 the median sale price | 3 a cent under the cheapest")
			&& (GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()).DumpPct == 50));

		// ── the limit, the cap and gems-or-sell, all in the wallet's currency
		GamerFarm.Core.SparePlan WalletPlan(int lowest, int median, GamerFarm.Core.SpareRules rules, int? sack = null) => GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
			Items = [shineItem, shineItem with { AssetId = 5002 }], Badges = new GamerFarm.Core.SpareBadges(new Dictionary<uint, int> { [444410] = 5 }, []),
			Rules = rules, Received = _ => mcNow.AddDays(-30), Price = _ => new GamerFarm.Core.MarketPrice(lowest, mcNow, median, 16), Currency = Cad,
			Sack = sack is int s ? new GamerFarm.Core.MarketPrice(s, mcNow, s, 4000) : null, GemValue = _ => 40, Now = mcNow });
		var overLimit = WalletPlan(57, 58, new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 50 });
		Check("price limit: compared in the wallet's own currency - CDN$ 0.58 is over a 0.50 limit (the dollar search said 0.39, under it), and says CAD",
			(overLimit.Actions.Count == 0) && overLimit.Decisions.Any(static d => d.Verdict == GamerFarm.Core.SpareVerdict.OverLimit && d.Why.ToEnglish() == "worth 0.58 CAD - over your price limit, never touched"),
			string.Join(" | ", overLimit.Decisions.Select(static d => d.Why.ToEnglish())));
		var dumpWorth = WalletPlan(10, 30, new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 25 });
		Check("price limit: a dumped cheapest listing doesn't make an item look cheap - worth is the higher of the two", dumpWorth.Count(GamerFarm.Core.SpareVerdict.OverLimit) == 1);
		var sells = WalletPlan(57, 58, new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 100, Action = 2 });
		Check("log line: the price says its currency - \"sells for 0.57 CAD, you get 0.50 CAD\", the day's cap counts its worth",
			sells.Actions.SingleOrDefault() is { ListCents: 57, PriceCents: 58 } sold && sold.Why.ToEnglish() == "sells for 0.57 CAD, you get 0.50 CAD",
			string.Join(" | ", sells.Decisions.Select(static d => d.Why.ToEnglish())));
		var gemsCad = WalletPlan(57, 58, new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 100 }, sack: 1500);
		var sellCad = WalletPlan(57, 58, new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 100 }, sack: 930);
		Check("gems or sell: both sides in the wallet's currency - 40 gems at a CDN$ 15.00 sack beat 0.50 CAD, at CDN$ 9.30 they don't",
			(gemsCad.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Gems) && (sellCad.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Sell));
		var noSale = WalletPlan(57, 0, new GamerFarm.Core.SpareRules { On = true, NewDays = 0, MaxPriceCents = 100 }, sack: 1500);
		Check("gems or sell: with no real sale price it's neither sold nor ground on a guess - kept until there is one", (noSale.Actions.Count == 0) && (noSale.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 1));
		GamerFarm.Core.SparePrices.Get = (path, _) => Task.FromResult<(string?, bool)>((path.Contains("Sack", StringComparison.Ordinal) ? Sample("priceoverview-sack-cad.json") : null, true));
		Check("gems or sell: a sack of gems is priced in the wallet's currency, one item, priceoverview",
			await GamerFarm.Core.SparePrices.PriceSackAsync(Cad, CancellationToken.None) && (GamerFarm.Core.SparePrices.Sack(Cad)?.Cents == 93) && (GamerFarm.Core.SparePrices.Sack(Eur) == null));

		// ── priced again right before listing, in each account's own currency
		var mcQuoteAsked = new List<string>();
		GamerFarm.Core.SparePrices.Get = (path, _) => {
			lock (mcQuoteAsked) mcQuoteAsked.Add(path);
			return Task.FromResult<(string?, bool)>((path.Contains("currency=20&", StringComparison.Ordinal) ? Sample("priceoverview-cad.json")
				: path.Contains("currency=3&", StringComparison.Ordinal) ? Sample("priceoverview-eur.json") : null, true));
		};
		var mcOffer = new GamerFarm.Core.Seller.Offer(5001, "Find Out", "The shine through darkness", 38, 38, 33, Shine);   // as the dollar search had it
		var cadOffer = (await GamerFarm.Core.Seller.RepriceAsync(mcOffer, Cad, 0, 50, null, null, CancellationToken.None)).Offer;
		var eurOffer = (await GamerFarm.Core.Seller.RepriceAsync(mcOffer, Eur, 0, 50, null, null, CancellationToken.None)).Offer;
		Check("two accounts, one Canadian and one in euros: each priced in its own currency just before listing - 0.57 CAD and 0.35 EUR, never each other's",
			cadOffer is { BuyerCents: 57 } && (cadOffer.YouGetCents == GamerFarm.Core.Seller.ReceiveFor(57)) && eurOffer is { BuyerCents: 35 }
			&& mcQuoteAsked.Count(static a => a.Contains("currency=20&", StringComparison.Ordinal)) == 1 && mcQuoteAsked.Count(static a => a.Contains("currency=3&", StringComparison.Ordinal)) == 1
			&& (GamerFarm.Core.MarketQuotes.Of(Shine, Cad)?.Lowest == 57) && (GamerFarm.Core.MarketQuotes.Of(Shine, Eur)?.Lowest == 36), string.Join(" ", mcQuoteAsked));
		var (overNow, overWhy) = await GamerFarm.Core.Seller.RepriceAsync(mcOffer, Cad, 0, 50, 50, null, CancellationToken.None);
		var (risen, risenWhy) = await GamerFarm.Core.Seller.RepriceAsync(mcOffer, Cad, 0, 50, null, static w => w <= 40, CancellationToken.None);
		Check("right before listing: now worth more than the limit, or more than was counted against the day's cap - kept, with the currency said",
			(overNow == null) && (overWhy.ToEnglish() == "worth 0.58 CAD now - over your price limit, not listed") && GamerFarm.Core.Seller.OverLimit(overWhy) && (risen == null) && risenWhy.ToEnglish().Contains("0.58 CAD", StringComparison.Ordinal));
		var (unknownCur, unknownWhy) = await GamerFarm.Core.Seller.RepriceAsync(mcOffer, 0, 0, 50, null, null, CancellationToken.None);
		Check("right before listing: no wallet currency known - kept, nothing asked", (unknownCur == null) && unknownWhy.ToEnglish().Contains("this account's currency", StringComparison.Ordinal));

		var mcNoCurrency = new GamerFarm.Core.Bot("mc-nocurrency", new GamerFarm.Config.BotConfig { SpareItems = true });
		mcBotsMade.Add(mcNoCurrency);
		var (listedNone, saidNone) = await new GamerFarm.Core.LiveSpareSteam(mcNoCurrency).SellAsync(
			[new GamerFarm.Core.SpareDecision(shineItem, GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("x"), 58, 0, 57, 50)], CancellationToken.None);
		var (lookNone, problemNone) = await GamerFarm.Core.SpareRun.ReadAsync(mcNoCurrency, CancellationToken.None);
		Check("an account whose wallet currency Steam hasn't said yet does nothing that depends on a price - no listing, no look",
			(listedNone == 0) && saidNone.Contains("wallet currency", StringComparison.Ordinal) && (lookNone == null) && (problemNone?.Contains("wallet currency", StringComparison.Ordinal) == true));

		// ── a hold stops a run that is already listing, before its next item
		var mcPosted = new List<ulong>();
		bool mcHeld = false;
		GamerFarm.Core.Seller.Offer MOffer(ulong id) => new(id, "Find Out", $"Card {id}", 57, 56, 49, $"444410-Card {id}");
		var running = await GamerFarm.Core.Seller.ListEachAsync([MOffer(1), MOffer(2), MOffer(3)],
			() => mcHeld ? new GamerFarm.Core.Said("Spare items was turned off on {0} - stopped before the next item", "mc") : null,
			static (o, _) => Task.FromResult<(GamerFarm.Core.Seller.Offer?, GamerFarm.Core.Said)>((o, default)),
			(o, _) => { mcPosted.Add(o.AssetId); mcHeld = true; return Task.FromResult((true, (string?) null)); },   // 'spare off' a second after the first went up
			static _ => Task.CompletedTask, CancellationToken.None);
		Check("hold: turned off a second after the first listing - nothing more goes up, and it says why",
			mcPosted.SequenceEqual([1UL]) && (running.Up.Count == 1) && (running.Stopped?.ToEnglish().Contains("stopped before the next item", StringComparison.Ordinal) == true));
		mcPosted.Clear();
		mcHeld = false;
		await GamerFarm.Core.Seller.ListEachAsync([MOffer(1), MOffer(2)],
			() => mcHeld ? GamerFarm.Modules.ScamWatch.OnHold("mc") : null,
			(o, _) => { mcHeld = true; return Task.FromResult<(GamerFarm.Core.Seller.Offer?, GamerFarm.Core.Said)>((o, default)); },   // held while it priced
			(o, _) => { mcPosted.Add(o.AssetId); return Task.FromResult((true, (string?) null)); },
			static _ => Task.CompletedTask, CancellationToken.None);
		Check("hold: asked again after pricing (a market request's time) - a scam-watch hold that came meanwhile lists nothing", mcPosted.Count == 0);
		mcPosted.Clear();
		var keptRun = await GamerFarm.Core.Seller.ListEachAsync([MOffer(1), MOffer(2)], static () => null,
			(o, _) => Task.FromResult<(GamerFarm.Core.Seller.Offer?, GamerFarm.Core.Said)>(o.AssetId == 1 ? (null, new GamerFarm.Core.Said("no sale in the last day, so no real price - kept")) : (o, default)),
			(o, _) => { mcPosted.Add(o.AssetId); return Task.FromResult((true, (string?) null)); }, static _ => Task.CompletedTask, CancellationToken.None);
		Check("listing: an item with no real price is kept and the rest go on", mcPosted.SequenceEqual([2UL]) && (keptRun.Kept.Single().Offer.AssetId == 1));

		var holdLedger = GamerFarm.Core.SpareLedger.Load("mc-hold");
		holdLedger.Approved = true;
		var holdSteam = new HoldingSteam(() => holdLedger.Approved = false);
		var gemPlan = new GamerFarm.Core.SparePlan([.. Enumerable.Range(1, 4).Select(i => new GamerFarm.Core.SpareDecision(shineItem with { AssetId = (ulong) i }, GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("x"), 5, 40))]);
		var holdDone = await GamerFarm.Core.SpareRun.ActAsync(gemPlan, new GamerFarm.Core.SpareRules { On = true, PerRun = 10, DailyItems = 10, DailyValueCents = 1000 }, holdLedger, holdSteam, "mc-hold",
			static () => DateTime.Now, CancellationToken.None);
		Check("hold: 'spare off' while a look turns items into gems stops it before the next item - and that one isn't counted",
			(holdSteam.Ground.Count == 1) && (holdDone.Stopped?.ToEnglish().Contains("stopped before the next item", StringComparison.Ordinal) == true) && (holdLedger.DoneItems == 1),
			$"{holdSteam.Ground.Count} {holdLedger.DoneItems} {holdDone.Stopped?.ToEnglish()}");
		var otherLedger = GamerFarm.Core.SpareLedger.Load("mc-other");
		otherLedger.Approved = true;
		Check("hold: spare items' listings ask the same hold before each one", GamerFarm.Core.SpareRun.Hold(holdLedger, "mc-hold") is { } h && h.ToEnglish().Contains("mc-hold", StringComparison.Ordinal)
			&& (GamerFarm.Core.SpareRun.Hold(otherLedger, "mc-other") == null));

		// ── nothing changes or gets rid of an item by default, on any new account
		var freshRobot = new GamerFarm.Config.BotConfig();
		var freshHuman = new GamerFarm.Config.BotConfig { LegitMode = true };
		GamerFarm.Config.Settings.ApplyLegitMode(freshHuman, wasLegit: false);
		Check("defaults: a freshly added robot and human-mode account - spare items off, packs never, points off, no packs made, sale events on (free things only)",
			new[] { freshRobot, freshHuman }.All(static c => !c.SpareItems && (c.OpenBoosterPacks == 0) && !c.SpendPoints && (c.BoosterPackGames.Count == 0) && c.SaleEvents && c.SaleEventsHumanToo)
			&& GamerFarm.Modules.SaleEvents.Allowed(freshHuman));
		var freshSteam = new FakeSpareSteam();
		var freshLedger = GamerFarm.Core.SpareLedger.Load("mc-fresh");
		await GamerFarm.Core.SpareRun.ActAsync(gemPlan, GamerFarm.Core.SpareRules.From(freshRobot), freshLedger, freshSteam, "mc-fresh", static () => DateTime.Now, CancellationToken.None);
		var freshPacks = GamerFarm.Core.Spare.PlanPacks([new(70, 444410, GamerFarm.Core.SpareKind.BoosterPack, "444410-Find Out Booster Pack", "Find Out Booster Pack", true, true)],
			freshRobot.OpenBoosterPacks, 0, [], _ => mcNow.AddDays(-30), new HashSet<ulong>(), _ => null, 24, mcNow);
		Check("defaults: so nothing is sold, ground, opened or bought on a new account", (freshSteam.Ground.Count == 0) && (freshSteam.Sold.Count == 0) && !freshPacks.Any(static p => p.Open)
			&& !GamerFarm.Modules.PointsLedger.Of("mc-fresh").Ok);
		var oldKey = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"SaleEventsInHumanMode\":false}")!;
		var chosenOff = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("{\"SaleEventsHumanToo\":false}")!;
		Check("sale events for human mode: a file that only had the old default gets the new one (on); an off chosen from now on stays off",
			oldKey.SaleEventsHumanToo && !chosenOff.SaleEventsHumanToo && System.Text.Json.JsonSerializer.Serialize(chosenOff).Contains("\"SaleEventsHumanToo\":false", StringComparison.Ordinal));

		// ── one switch: on through its preview, off clears it
		var mcMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var mcBots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mcMgr)!;
		var sw = new GamerFarm.Core.Bot("mc-switch", new GamerFarm.Config.BotConfig());
		mcBotsMade.Add(sw);
		mcBots[sw.Name] = sw;
		GamerFarm.Config.ConfigStore.SaveBot(sw.Name, sw.Cfg);
		var mcWeb = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
		MethodInfo mcSave = typeof(GamerFarm.Web.WebHost).GetMethod("SaveBotFromPage", BindingFlags.NonPublic | BindingFlags.Static)!;
		mcSave.Invoke(null, [sw, new System.Text.Json.Nodes.JsonObject { ["SpareItems"] = true, ["SpendPoints"] = true }, mcWeb]);
		Check("switch: a plain settings save can't turn spare items or points on - only the confirm popup can (never on-but-waiting)",
			!sw.Cfg.SpareItems && !sw.Cfg.SpendPoints && !GamerFarm.Core.SpareLedger.Load(sw.Name).Approved);
		string swOn = GamerFarm.Core.Switches.Set(sw, GamerFarm.Core.Switches.Spare, true);
		GamerFarm.Core.Switches.Set(sw, GamerFarm.Core.Switches.Points, true);
		Check("switch: \"Turn on\" in the popup (the dashboard's switch call) turns it on and approves it in one step, saved",
			GamerFarm.Core.Switches.SpareOn(sw.Cfg, sw.Name) && sw.Cfg.SpendPoints && GamerFarm.Modules.PointsLedger.Approved(sw) && swOn.Contains("Spare items is on", StringComparison.Ordinal)
			&& GamerFarm.Config.ConfigStore.LoadBot(sw.Name) is { SpareItems: true, SpendPoints: true });
		mcSave.Invoke(null, [sw, new System.Text.Json.Nodes.JsonObject { ["SpareItems"] = false, ["SpendPoints"] = false }, mcWeb]);
		Check("switch: off is off - the go-ahead is cleared too", !sw.Cfg.SpareItems && !GamerFarm.Core.SpareLedger.Load(sw.Name).Approved && !GamerFarm.Modules.PointsLedger.Approved(sw));
		string setOn = await Commands.RunAsync(mcMgr, "set mc-switch SpareItems on");
		Check("console: 'set <account> SpareItems on' answers with the preview and how to confirm - and stays off",
			!sw.Cfg.SpareItems && setOn.Contains("To turn it on, type: spare on mc-switch", StringComparison.Ordinal) && setOn.Contains("Limits:", StringComparison.Ordinal), setOn);
		string setPoints = await Commands.RunAsync(mcMgr, "set mc-switch SpendPoints on");
		Check("console: ...and for Steam Points ('points on <account>')", !sw.Cfg.SpendPoints && setPoints.Contains("To turn it on, type: points on mc-switch", StringComparison.Ordinal), setPoints);
		await Commands.RunAsync(mcMgr, "spare on mc-switch");
		await Commands.RunAsync(mcMgr, "points on mc-switch");
		bool bothOn = GamerFarm.Core.Switches.SpareOn(sw.Cfg, sw.Name) && sw.Cfg.SpendPoints && GamerFarm.Modules.PointsLedger.Approved(sw);
		string setOff = await Commands.RunAsync(mcMgr, "set mc-switch SpareItems off");
		await Commands.RunAsync(mcMgr, "points off mc-switch");
		Check("console: 'spare on' / 'points on' turn it on in one go; 'set ... off' and 'points off' turn it off and clear it",
			bothOn && !sw.Cfg.SpareItems && !GamerFarm.Core.SpareLedger.Load(sw.Name).Approved && !sw.Cfg.SpendPoints && !GamerFarm.Modules.PointsLedger.Approved(sw), setOff);
		await Commands.RunAsync(mcMgr, "spare ok mc-switch");
		bool aliasOn = GamerFarm.Core.Switches.SpareOn(sw.Cfg, sw.Name);
		await Commands.RunAsync(mcMgr, "spare hold mc-switch");
		Check("console: the old 'spare ok' / 'spare hold' still work, as on and off", aliasOn && !sw.Cfg.SpareItems && !GamerFarm.Core.SpareLedger.Load(sw.Name).Approved);
		Check("Steam chat: can turn spare items off, never on", Commands.SteamChatRefusesAnswer(mcMgr, "spare on mc-switch") && Commands.SteamChatRefusesAnswer(mcMgr, "spare mc-switch on")
			&& !Commands.SteamChatRefusesAnswer(mcMgr, "spare off mc-switch") && Commands.SteamChatRefusesAnswer(mcMgr, "points on mc-switch"));

		// An earlier 1.8.0 build left it on without its go-ahead: comes back off, said once.
		GamerFarm.Config.ConfigStore.SaveBot("mc-devstate", new GamerFarm.Config.BotConfig { SpareItems = true, SpendPoints = true });
		lock (mcHeard) mcHeard.Clear();
		var devState = GamerFarm.Config.ConfigStore.LoadBot("mc-devstate")!;
		var devAgain = GamerFarm.Config.ConfigStore.LoadBot("mc-devstate")!;
		Check("upgrade: on but never approved (an earlier build) shows as OFF, with a one-time notice",
			!devState.SpareItems && !devState.SpendPoints && !devAgain.SpareItems
			&& mcHeard.Count(static t => t.Contains("Spare items is off until you turn it on in Settings", StringComparison.Ordinal)) == 1, string.Join(" | ", mcHeard));

		// ── the walkthrough and the docs say items are safe by default
		string mcApp = File.ReadAllText(Path.Combine(mcRepo, "src", "GamerFarm", "wwwroot", "app.js"));
		Check("walkthrough: shows \"Your items are safe by default\" - in the finish step and in the last step of a replay",
			mcApp.Contains("t('Your items are safe by default')", StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.Matches(mcApp, @"\$\{safeItemsNote\(\)\}").Count == 2
			&& mcApp.Contains("spending Steam Points, buying cards and card swaps are all off until you switch them on", StringComparison.Ordinal));
		Check("docs: README and start-here say items are safe by default, and nothing says 'spare ok' or 'points ok' any more",
			new[] { "README.md", Path.Combine("docs", "start-here.md") }.All(f => File.ReadAllText(Path.Combine(mcRepo, f)).Contains("**Your items are safe by default.**", StringComparison.Ordinal))
			&& new[] { "README.md", Path.Combine("docs", "start-here.md"), Path.Combine("docs", "cards-and-idling.md"), Path.Combine("docs", "settings.md") }
				.All(f => !System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(Path.Combine(mcRepo, f)), "(spare|points) (ok|hold)")));

		// ── human-mode sale events: one name for the setting everywhere - the file, /api/config, the dashboard, the console
		var seHuman = new GamerFarm.Core.Bot("mc-salehuman", new GamerFarm.Config.BotConfig { LegitMode = true });
		mcBotsMade.Add(seHuman);
		mcBots[seHuman.Name] = seHuman;
		GamerFarm.Config.ConfigStore.SaveBot(seHuman.Name, seHuman.Cfg);
		var seSent = System.Text.Json.JsonSerializer.SerializeToNode(seHuman.Cfg, mcWeb)!.AsObject();
		Check("settings page: every per-account and global setting is sent by /api/config under the name the dashboard asks for",
			GamerFarm.Config.Settings.Bot.All(d => seSent.ContainsKey(d.Name))
			&& GamerFarm.Config.Settings.Global.All(d => System.Text.Json.JsonSerializer.SerializeToNode(new GamerFarm.Config.GlobalConfig(), mcWeb)!.AsObject().ContainsKey(d.Name))
			&& (seSent["SaleEventsHumanToo"]?.GetValue<bool>() == true),
			string.Join(", ", GamerFarm.Config.Settings.Bot.Where(d => !seSent.ContainsKey(d.Name)).Select(static d => d.Name)));
		mcSave.Invoke(null, [seHuman, new System.Text.Json.Nodes.JsonObject { ["SaleEventsHumanToo"] = false }, mcWeb]);
		bool seOffSaved = !seHuman.Cfg.SaleEventsHumanToo && (GamerFarm.Config.ConfigStore.LoadBot(seHuman.Name)?.SaleEventsHumanToo == false);
		mcSave.Invoke(null, [seHuman, new System.Text.Json.Nodes.JsonObject { ["SaleEventsHumanToo"] = true }, mcWeb]);
		string seSetOff = await Commands.RunAsync(mcMgr, "set mc-salehuman SaleEventsHumanToo off");
		Check("sale events for human mode: \"Human-mode accounts too\" saved off from the dashboard stays off (in the file too), back on, and 'set' changes it",
			seOffSaved && !seHuman.Cfg.SaleEventsHumanToo && !GamerFarm.Modules.SaleEvents.Allowed(seHuman.Cfg), seSetOff);
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "mc-oldsale.json"), "{\"LegitMode\":true,\"SaleEventsInHumanMode\":false}");
		File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "mc-newsale.json"), "{\"LegitMode\":true,\"SaleEventsHumanToo\":false}");
		Check("sale events for human mode: an account file with only the old automatic off comes back on; an off saved under the new name stays off",
			(GamerFarm.Config.ConfigStore.LoadBot("mc-oldsale")?.SaleEventsHumanToo == true) && (GamerFarm.Config.ConfigStore.LoadBot("mc-newsale")?.SaleEventsHumanToo == false));

		// ── 'set <account> SpareItems|SpendPoints <value>': every on and off word goes through the switch
		var spell = new GamerFarm.Core.Bot("mc-spell", new GamerFarm.Config.BotConfig());
		mcBotsMade.Add(spell);
		mcBots[spell.Name] = spell;
		GamerFarm.Config.ConfigStore.SaveBot(spell.Name, spell.Cfg);
		bool PointsOnNow() => spell.Cfg.SpendPoints && GamerFarm.Modules.PointsLedger.Approved(spell);
		var spellBad = new List<string>();

		foreach (string off in new[] { "off", "false", "no", "n", "0", "OFF", "N", "No" }) {
			GamerFarm.Core.Switches.Set(spell, GamerFarm.Core.Switches.Spare, true);
			GamerFarm.Core.Switches.Set(spell, GamerFarm.Core.Switches.Points, true);
			await Commands.RunAsync(mcMgr, $"set mc-spell SpareItems {off}");
			await Commands.RunAsync(mcMgr, $"set mc-spell SpendPoints {off}");

			if (spell.Cfg.SpareItems || GamerFarm.Core.SpareLedger.Load(spell.Name).Approved || spell.Cfg.SpendPoints || GamerFarm.Modules.PointsLedger.Approved(spell)) {
				spellBad.Add("off:" + off);
			}
		}

		foreach (string on in new[] { "on", "true", "yes", "y", "1", "ON", "Y", "Yes" }) {
			string spareReply = await Commands.RunAsync(mcMgr, $"set mc-spell SpareItems {on}");
			string pointsReply = await Commands.RunAsync(mcMgr, $"set mc-spell SpendPoints {on}");

			if (spell.Cfg.SpareItems || GamerFarm.Core.SpareLedger.Load(spell.Name).Approved || PointsOnNow()
				|| !spareReply.Contains("To turn it on, type: spare on mc-spell", StringComparison.Ordinal) || !pointsReply.Contains("To turn it on, type: points on mc-spell", StringComparison.Ordinal)) {
				spellBad.Add("on:" + on);
			}
		}

		Check("console: 'set <account> SpareItems|SpendPoints' - every word for off (n, no, 0, false...) turns it off and clears the go-ahead; every word for on (y, yes, 1...) only shows the preview",
			spellBad.Count == 0, string.Join(" ", spellBad));
		MethodInfo mcPlainSet = typeof(Commands).GetMethod("Set", BindingFlags.NonPublic | BindingFlags.Static, [typeof(GamerFarm.Core.BotManager), typeof(string[]), typeof(string)])!;
		mcPlainSet.Invoke(null, [mcMgr, new[] { "mc-spell", "SpareItems", "y" }, "set mc-spell SpareItems y"]);
		mcPlainSet.Invoke(null, [mcMgr, new[] { "mc-spell", "SpendPoints", "y" }, "set mc-spell SpendPoints y"]);
		bool plainCantOn = !spell.Cfg.SpareItems && !spell.Cfg.SpendPoints && (GamerFarm.Config.ConfigStore.LoadBot(spell.Name) is { SpareItems: false, SpendPoints: false });
		GamerFarm.Core.Switches.Set(spell, GamerFarm.Core.Switches.Spare, true);
		GamerFarm.Core.Switches.Set(spell, GamerFarm.Core.Switches.Points, true);
		mcPlainSet.Invoke(null, [mcMgr, new[] { "mc-spell", "SpareItems", "n" }, "set mc-spell SpareItems n"]);
		mcPlainSet.Invoke(null, [mcMgr, new[] { "mc-spell", "SpendPoints", "n" }, "set mc-spell SpendPoints n"]);
		Check("console: the plain 'set' underneath can't turn either on without its preview, and its off clears the go-ahead too",
			plainCantOn && !GamerFarm.Core.SpareLedger.Load(spell.Name).Approved && !GamerFarm.Modules.PointsLedger.Approved(spell));
		string spellOdd = await Commands.RunAsync(mcMgr, "set mc-spell SpareItems maybe");
		Check("console: a word that's neither on nor off changes nothing", !spell.Cfg.SpareItems && !GamerFarm.Core.SpareLedger.Load(spell.Name).Approved, spellOdd);

		// ── Steam Points turned off while a look is buying: nothing more is bought
		string ptsSamples = Path.Combine(AppContext.BaseDirectory, "samples", "points");
		var midRun = new GamerFarm.Core.Bot("mc-ptsmid", new GamerFarm.Config.BotConfig { PointsOk = true });
		mcBotsMade.Add(midRun);
		var midSteam = new FakePointsSteam {
			Balance = 5000, Badges = File.ReadAllText(Path.Combine(ptsSamples, "query-badges.json")), Levels = File.ReadAllText(Path.Combine(ptsSamples, "inventory-level5.json"))
		};
		midSteam.AfterReads = (1, () => GamerFarm.Core.Switches.Set(midRun, GamerFarm.Core.Switches.Points, false));   // 'points off' while it reads again before buying
		var midResult = await new GamerFarm.Modules.PointsSpender(midRun, midSteam).LookAsync(GamerFarm.Modules.PointsSpender.Mode.Now, CancellationToken.None);
		Check("Steam Points: turned off while a look is about to buy - nothing is bought, and it says why",
			(midSteam.Bought.Count == 0) && midResult.Problem.Contains("turned off", StringComparison.Ordinal), $"{midSteam.Bought.Count} | {midResult.Problem}");
		var midOn = new GamerFarm.Core.Bot("mc-ptsmid2", new GamerFarm.Config.BotConfig { PointsOk = true });
		mcBotsMade.Add(midOn);
		var midOnSteam = new FakePointsSteam { Balance = 5000, Badges = midSteam.Badges, Levels = midSteam.Levels };
		await new GamerFarm.Modules.PointsSpender(midOn, midOnSteam).LookAsync(GamerFarm.Modules.PointsSpender.Mode.Now, CancellationToken.None);
		Check("Steam Points: left on, the same look buys", midOnSteam.Bought.Count == 1);

		// ── the Turn-on popup says everything switching on starts: unopened packs and gem sacks too
		var packsSold = new GamerFarm.Core.Bot("mc-alsosell", new GamerFarm.Config.BotConfig { BoosterUnopened = 2, SpareGems = 4 });
		var packsSent = new GamerFarm.Core.Bot("mc-alsosend", new GamerFarm.Config.BotConfig { BoosterUnopened = 1, BoosterSendTo = "mainacct", SpareGems = 3, SpareGemsSendTo = "altacct" });
		var packsKept = new GamerFarm.Core.Bot("mc-alsokeep", new GamerFarm.Config.BotConfig());
		mcBotsMade.AddRange([packsSold, packsSent, packsKept]);
		mcBots[packsSold.Name] = packsSold;
		string soldLimits = GamerFarm.Core.SpareRun.Limits(packsSold), sentLimits = GamerFarm.Core.SpareRun.Limits(packsSent), keptLimits = GamerFarm.Core.SpareRun.Limits(packsKept);
		string popup = await Commands.SwitchPreviewAsync(packsSold, GamerFarm.Core.Switches.Spare, CancellationToken.None);
		Check("switch preview: selling or sending unopened packs and gem sacks is said when it's set - and not when it isn't",
			soldLimits.Contains("booster packs it doesn't open are sold", StringComparison.Ordinal) && soldLimits.Contains("one sack is sold each look", StringComparison.Ordinal)
			&& sentLimits.Contains("booster packs it doesn't open are sent to mainacct", StringComparison.Ordinal) && sentLimits.Contains("the sacks sent to altacct", StringComparison.Ordinal)
			&& !keptLimits.Contains("Also:", StringComparison.Ordinal) && popup.Contains("booster packs it doesn't open are sold", StringComparison.Ordinal),
			soldLimits + " || " + sentLimits);

		// The pop-up asks by the word in its row of SWITCH_POPUPS (app.js): every row's word has to name its own switch.
		var popupRows = System.Text.RegularExpressions.Regex.Matches(mcApp, @"^  (\w+): \{\r?\n    word: '(\w+)',", System.Text.RegularExpressions.RegexOptions.Multiline)
			.Select(static m => (Setting: m.Groups[1].Value, Word: m.Groups[2].Value)).ToList();
		Check("switch preview: the words the dashboard asks the preview by ('spare', 'points') are understood - it answered 400 and the popup said \"No preview\"",
			popupRows.Count >= 2 && popupRows.All(static r => GamerFarm.Core.Switches.FeatureOfWord(r.Word) == r.Setting)
			&& popupRows.Contains(("SpareItems", "spare")) && popupRows.Contains(("SpendPoints", "points"))
			&& (GamerFarm.Core.Switches.FeatureOfWord("SpareItems") == GamerFarm.Core.Switches.Spare) && (GamerFarm.Core.Switches.FeatureOfWord("gems") == null)
			&& File.ReadAllText(Path.Combine(mcRepo, "src", "GamerFarm", "Web", "WebHost.cs")).Contains("Switches.FeatureOfWord(feature)", StringComparison.Ordinal));

		// ── money said with its currency: packs from the US-dollar search, a sack at what it really went up for
		var packWhy = GamerFarm.Core.Spare.PlanPacks([new(71, 444410, GamerFarm.Core.SpareKind.BoosterPack, "444410-Find Out Booster Pack", "Find Out Booster Pack", true, true)],
			1, 0, [], _ => mcNow.AddDays(-30), new HashSet<ulong>(), _ => new GamerFarm.Core.Spare.PackPrices(new GamerFarm.Core.MarketPrice(100, mcNow, 100, 5), [10, 10, 10], mcNow), 24, mcNow)
			.Single().Why.ToEnglish();
		Check("booster packs: the pack and its cards are compared in US dollars and say so (\"US$\")",
			System.Text.RegularExpressions.Regex.Matches(packWhy, @"US\$\d+\.\d\d").Count == 2, packWhy);
		var sackItem = new GamerFarm.Core.SpareItem(9001, 753, GamerFarm.Core.SpareKind.GemSack, "753-Sack of Gems", "Sack of Gems", true, true);
		var sackLedger = GamerFarm.Core.SpareLedger.Load("mc-sack");
		sackLedger.Approved = true;
		var sackSaid = await GamerFarm.Core.SpareRun.GemsAfterAsync([sackItem], 4, 0, "", new RepricedSpareSteam(("0.95 CAD", "0.83 CAD")),
			s => new GamerFarm.Core.SpareDecision(s, GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("sack of gems"), 93, 0, 92, 80),
			new GamerFarm.Core.SpareRules { On = true, DailyItems = 10, DailyValueCents = 10000 }, sackLedger, static () => DateTime.Now, "mc-sack", CancellationToken.None);
		Check("gems: a sack listed is reported at the price it really went up for, with the wallet's currency - not the plan's",
			sackSaid.Any(static s => s.ToEnglish() == "listed a sack of gems for 0.95 CAD, you get 0.83 CAD"), string.Join(" | ", sackSaid.Select(static s => s.ToEnglish())));

		// ── unsold listings: taken down only to go up again at a lower price
		var ourListing = new GamerFarm.Core.Seller.Listing(1, 5001, Shine, GamerFarm.Core.Seller.ReceiveFor(29), mcNow.AddDays(-8), false);   // listed at 0.29, a cent under its 0.30 sales
		GamerFarm.Core.MarketQuote Quote(int? lowest, int? median, int sales) => new(Shine, Cad, lowest, median, sales, mcNow.Ticks);
		Check("relist: a listing a cent under the real price, above a dumped one, stays up - it would only go back up at the same price",
			!GamerFarm.Core.Seller.Undercut(ourListing, Quote(10, 30, 5), 0, 50) && !GamerFarm.Core.Seller.Undercut(ourListing, Quote(28, 30, 5), 0, 50));
		Check("relist: the real price fell (sold for 0.25 now, someone at 0.24) - it comes down to go up lower",
			GamerFarm.Core.Seller.Undercut(ourListing, Quote(24, 25, 5), 0, 50) && GamerFarm.Core.Seller.Undercut(ourListing, Quote(20, 30, 5), 1, 50));
		Check("relist: no price for certain, or ours is the cheapest - left up",
			!GamerFarm.Core.Seller.Undercut(ourListing, null, 0, 50) && !GamerFarm.Core.Seller.Undercut(ourListing, Quote(24, null, 0), 0, 50)
			&& !GamerFarm.Core.Seller.Undercut(ourListing, Quote(29, 20, 5), 1, 50));

		// ── Steam chat: turning Steam Points off is fine from anywhere, as spare items
		Check("Steam chat: 'points off' and 'points hold' are allowed there, 'points on' and 'points ok' still aren't",
			!Commands.SteamChatRefusesAnswer(mcMgr, "points off mc-switch") && !Commands.SteamChatRefusesAnswer(mcMgr, "points mc-switch hold") && !Commands.SteamChatRefusesAnswer(mcMgr, "points off")
			&& Commands.SteamChatRefusesAnswer(mcMgr, "points on mc-switch") && Commands.SteamChatRefusesAnswer(mcMgr, "points mc-switch ok"));

		// ── nothing anyone reads still says the old words or an old default
		var oldWords = new List<string>();
		var readFiles = new List<string> {
			Path.Combine(mcRepo, "src", "GamerFarm", "Tutorial.cs"), Path.Combine(mcRepo, "src", "GamerFarm", "Config", "Settings.cs"),
			Path.Combine(mcRepo, "src", "GamerFarm", "wwwroot", "app.js"), Path.Combine(mcRepo, "README.md")
		};
		readFiles.AddRange(Directory.GetFiles(Path.Combine(mcRepo, "src", "GamerFarm"), "Commands*.cs"));
		readFiles.AddRange(Directory.GetFiles(Path.Combine(mcRepo, "src", "GamerFarm", "wwwroot", "lang"), "*.json"));
		readFiles.AddRange(Directory.GetFiles(Path.Combine(mcRepo, "docs"), "*.md", SearchOption.AllDirectories));

		foreach (string f in readFiles) {
			bool code = f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".js", StringComparison.Ordinal);
			int n = 0;

			foreach (string line in File.ReadAllLines(f)) {
				n++;
				string t = line.TrimStart();

				// Comments are for whoever reads the code, not shown to anybody.
				if (code && (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith('*'))) {
					continue;
				}

				if (System.Text.RegularExpressions.Regex.IsMatch(line, @"\b(spare|points|gems) ok\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) {
					oldWords.Add($"{Path.GetFileName(f)}:{n}");
				}
			}
		}

		string tutorialFree = GamerFarm.Tutorial.Render(mcMgr, "free");
		Check("words: nothing anyone reads says 'spare ok', 'points ok' or 'gems ok' any more, and the walkthrough says packs never open by default",
			(oldWords.Count == 0) && tutorialFree.Contains("never by default", StringComparison.Ordinal) && !tutorialFree.Contains("by default only when", StringComparison.Ordinal),
			string.Join(" ", oldWords));
	} finally {
		GamerFarm.Log.Published -= mcOnHeard;
		foreach (var b in mcBotsMade) await b.DisposeAsync();
		GamerFarm.Config.Live.Global = liveWas;
		GamerFarm.Log.Suppressed = wasSuppressed;
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		GamerFarm.Modules.PointsLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(mcRoot);   // tried again while a late write lets go (slow Macs)
	}
}
}
