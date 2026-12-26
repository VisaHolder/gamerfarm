using System.Reflection;
using GamerFarm;
using GamerFarm.Config;
using GamerFarm.Core;
using GamerFarm.Modules;
using SteamKit2;
using SteamKit2.Internal;

/// <summary>
/// Per-account risk opt-ins for achievement writes (all off by default): each switch lifts only its own verdict,
/// hard blocks stay hard, and a stats_failed_validation refusal parks the whole game whatever the switches say.
/// </summary>
static class CoopOptInChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
		string Src(string rel) => File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");

		string[] names = ["AllowCoopAchievements", "AllowAntiCheatAchievements", "AllowServiceAchievements", "AllowFamilyAchievements"];
		BotConfig Fresh() => new();
		BotConfig AllOn() => new() { AllowCoopAchievements = true, AllowAntiCheatAchievements = true, AllowServiceAchievements = true, AllowFamilyAchievements = true };
		BotConfig Only(string name) {
			BotConfig c = Fresh();
			typeof(BotConfig).GetProperty(name)!.SetValue(c, true);
			return c;
		}

		var vSafe = AchievementSafety.Verdict.Safe;
		var vUnknown = AchievementSafety.Verdict.Unknown;
		var vNotAGame = AchievementSafety.Verdict.NotAGame;
		var vNotSingle = AchievementSafety.Verdict.NotSingle;
		var vAntiCheat = AchievementSafety.Verdict.AntiCheat;
		var vService = AchievementSafety.Verdict.Service;
		var vMulti = AchievementSafety.Verdict.Multiplayer;
		var vBorrowed = AchievementSafety.Verdict.Borrowed;
		var vNoLibrary = AchievementSafety.Verdict.NoLibrary;

		// Schedule I-like: single-player + co-op + online co-op, no anti-cheat, no publisher service.
		GameCatalog.Facts coop = new(true, true, true, 50000, Multi: true);
		GameCatalog.Facts vac = new(true, true, true, 50000, AntiCheat: true);
		GameCatalog.Facts service = new(true, true, true, 50000, Service: true);
		GameCatalog.Facts plain = new(true, true, true, 90000);
		GameCatalog.Facts notGame = new(false, true, false, 100, Multi: true);
		GameCatalog.Facts notSingle = new(true, false, true, 100, Multi: true);
		GameCatalog.Facts multiAndVac = new(true, true, true, 50000, Multi: true, AntiCheat: true);
		GameCatalog.Facts multiAndService = new(true, true, true, 50000, Multi: true, Service: true);

		// ── defaults and settings shape ──
		BotConfig off = Fresh();
		Check("coop opt-in: all four risk switches default off",
			!off.AllowCoopAchievements && !off.AllowAntiCheatAchievements && !off.AllowServiceAchievements && !off.AllowFamilyAchievements);
		Check("coop opt-in: every switch exists in the achievements Earning section, advanced, under Unlock achievements",
			names.All(n => Settings.FindBot(n) is { Kind: SettingKind.Bool, Advanced: true, Group: "Earning", ShowWhen: "UnlockAchievements=true" }));
		string[] riskWords = ["NO anti-cheat and NO online service", "publisher ban with no appeal", "publisher account", "lender's account"];
		string tipTrouble = string.Join(" | ", names.Where((n, i) => {
			string tip = Settings.FindBot(n)?.Tooltip ?? "";
			return !tip.Contains("Off by default", StringComparison.Ordinal)
				|| !tip.Contains("stats_failed_validation", StringComparison.Ordinal)
				|| !tip.Contains(riskWords[i], StringComparison.Ordinal);
		}));
		Check("coop opt-in: every tooltip warns about its risk, says off by default and mentions stats_failed_validation",
			tipTrouble.Length == 0, tipTrouble);
		Check("coop opt-in: the co-op tooltip documents the interaction with Skip multiplayer achievements",
			Settings.FindBot("AllowCoopAchievements")!.Tooltip.Contains("\"Skip multiplayer achievements\" still filters", StringComparison.Ordinal));
		Check("coop opt-in: Skip multiplayer achievements is still on by default for human mode and independent",
			new BotConfig { LegitMode = true }.AchievementSkipMultiplayer && !new BotConfig { LegitMode = false }.AchievementSkipMultiplayer
			&& AchievementPacer.IsMultiplayer(new Achievement { Name = "A", Display = "Co-op with friends", StatId = 1, Bit = 0, Unlocked = false, Protected = false }, true));

		// ── strict Judge untouched, Decide equals Judge with all switches off ──
		(GameCatalog.Facts? Facts, bool? Borrowed)[] cases = [
			(null, false), (coop, false), (coop, true), (coop, null), (vac, false), (service, false),
			(plain, false), (plain, true), (plain, null), (notGame, false), (notSingle, false),
			(notGame, true), (notSingle, true), (multiAndVac, false), (multiAndService, false)
		];
		Check("coop opt-in: with all switches off, Decide is exactly the strict Judge on every case",
			cases.All(c => AchievementSafety.Decide(off, c.Facts, c.Borrowed) == AchievementSafety.Judge(c.Facts, c.Borrowed)));

		// ── each switch relaxes ONLY its own verdict ──
		Check("coop opt-in: default off refuses the Schedule I-like game everywhere",
			AchievementSafety.Decide(off, coop, false) == vMulti && !AchievementSafety.Allow(off, coop, false)
			&& AchievementBoost.HuntRefuses(vMulti) != null);
		Check("coop opt-in: AllowCoopAchievements allows only Multiplayer, not AntiCheat, Service or Borrowed",
			AchievementSafety.Decide(Only("AllowCoopAchievements"), coop, false) == vSafe
			&& AchievementSafety.Decide(Only("AllowCoopAchievements"), vac, false) == vAntiCheat
			&& AchievementSafety.Decide(Only("AllowCoopAchievements"), service, false) == vService
			&& AchievementSafety.Decide(Only("AllowCoopAchievements"), plain, true) == vBorrowed);
		Check("coop opt-in: AllowAntiCheatAchievements allows only AntiCheat, not Multiplayer, Service or Borrowed",
			AchievementSafety.Decide(Only("AllowAntiCheatAchievements"), vac, false) == vSafe
			&& AchievementSafety.Decide(Only("AllowAntiCheatAchievements"), coop, false) == vMulti
			&& AchievementSafety.Decide(Only("AllowAntiCheatAchievements"), service, false) == vService
			&& AchievementSafety.Decide(Only("AllowAntiCheatAchievements"), plain, true) == vBorrowed);
		Check("coop opt-in: AllowServiceAchievements allows only Service, not AntiCheat, Multiplayer or Borrowed",
			AchievementSafety.Decide(Only("AllowServiceAchievements"), service, false) == vSafe
			&& AchievementSafety.Decide(Only("AllowServiceAchievements"), vac, false) == vAntiCheat
			&& AchievementSafety.Decide(Only("AllowServiceAchievements"), coop, false) == vMulti
			&& AchievementSafety.Decide(Only("AllowServiceAchievements"), plain, true) == vBorrowed);
		Check("coop opt-in: AllowFamilyAchievements allows only Borrowed, not AntiCheat, Service or Multiplayer",
			AchievementSafety.Decide(Only("AllowFamilyAchievements"), plain, true) == vSafe
			&& AchievementSafety.Decide(Only("AllowFamilyAchievements"), vac, false) == vAntiCheat
			&& AchievementSafety.Decide(Only("AllowFamilyAchievements"), service, false) == vService
			&& AchievementSafety.Decide(Only("AllowFamilyAchievements"), coop, false) == vMulti);
		Check("coop opt-in: one switch never enables another - a game with two risks needs both",
			AchievementSafety.Decide(Only("AllowCoopAchievements"), multiAndVac, false) == vAntiCheat
			&& AchievementSafety.Decide(Only("AllowAntiCheatAchievements"), multiAndVac, false) == vMulti
			&& AchievementSafety.Decide(new BotConfig { AllowCoopAchievements = true, AllowAntiCheatAchievements = true }, multiAndVac, false) == vSafe
			&& AchievementSafety.Decide(Only("AllowServiceAchievements"), multiAndService, false) == vMulti
			&& AchievementSafety.Decide(new BotConfig { AllowCoopAchievements = true, AllowServiceAchievements = true }, multiAndService, false) == vSafe
			&& AchievementSafety.Decide(new BotConfig { AllowCoopAchievements = true, AllowFamilyAchievements = true }, coop, true) == vSafe
			&& AchievementSafety.Decide(Only("AllowCoopAchievements"), coop, true) == vBorrowed);

		// ── hard blocks that no switch may lift ──
		BotConfig all = AllOn();
		Check("coop opt-in: Unknown, NotAGame, NotSingle and NoLibrary stay blocked with all four switches on",
			AchievementSafety.Decide(all, null, false) == vUnknown
			&& AchievementSafety.Decide(all, notGame, false) == vNotAGame
			&& AchievementSafety.Decide(all, notSingle, false) == vNotSingle
			&& AchievementSafety.Decide(all, coop, null) == vNoLibrary
			&& AchievementSafety.Decide(all, plain, null) == vNoLibrary
			&& AchievementSafety.Decide(all, vac, null) == vNoLibrary
			&& !AchievementSafety.Allow(all, null, false)
			&& !AchievementSafety.Allow(all, notGame, false)
			&& !AchievementSafety.Allow(all, notSingle, false)
			&& !AchievementSafety.Allow(all, coop, null));

		// ── bot-boundary decisions (Known, CheckAsync, Targets, WhyNot) ──
		string realRoot = ConfigStore.Root;
		string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-coop-optin-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(tmpRoot, "config", "state"));
		ConfigStore.UseRoot(tmpRoot);

		try {
			const uint coopApp = 4_100_000_001, vacApp = 4_100_000_002, serviceApp = 4_100_000_003,
				familyApp = 4_100_000_004, plainApp = 4_100_000_005;
			GameCatalog.PutForTests(coopApp, coop);
			GameCatalog.PutForTests(vacApp, vac);
			GameCatalog.PutForTests(serviceApp, service);
			GameCatalog.PutForTests(familyApp, plain);
			GameCatalog.PutForTests(plainApp, plain);

			await using Bot bot = new("coop-optin-check", Fresh());
			Library lib = bot.Library;
			typeof(Library).GetProperty(nameof(Library.Ready), BindingFlags.Instance | BindingFlags.Public)!.SetValue(lib, true);
			Dictionary<uint, Library.Entry> byApp = (Dictionary<uint, Library.Entry>) typeof(Library).GetField("_byApp", Priv)!.GetValue(lib)!;
			foreach (uint app in (uint[]) [coopApp, vacApp, serviceApp, plainApp]) {
				byApp[app] = new Library.Entry(app, "Owned " + app, 100, DateTime.UtcNow, 0);
			}
			byApp[familyApp] = new Library.Entry(familyApp, "Borrowed " + familyApp, 100, DateTime.UtcNow, 76561198000000001);

			Check("coop opt-in: Known and CheckAsync follow the account's switches, while Judge stays strict",
				AchievementSafety.Known(bot, coopApp) == vMulti
				&& await AchievementSafety.CheckAsync(bot, coopApp, CancellationToken.None) == vMulti
				&& AchievementSafety.Judge(coop, false) == vMulti);

			bot.Cfg.AllowCoopAchievements = true;
			Check("coop opt-in: Known, CheckAsync and the hunt's refusal use AllowCoopAchievements",
				AchievementSafety.Known(bot, coopApp) == vSafe
				&& await AchievementSafety.CheckAsync(bot, coopApp, CancellationToken.None) == vSafe
				&& AchievementBoost.HuntRefuses(AchievementSafety.Known(bot, coopApp)) == null
				&& AchievementSafety.Known(bot, vacApp) == vAntiCheat
				&& AchievementSafety.Known(bot, serviceApp) == vService
				&& AchievementSafety.Known(bot, familyApp) == vBorrowed);

			bot.Cfg.AllowAntiCheatAchievements = true;
			bot.Cfg.AllowServiceAchievements = true;
			bot.Cfg.AllowFamilyAchievements = true;
			Check("coop opt-in: with all four on, every opted-in risk is allowed at the bot boundary",
				AchievementSafety.Known(bot, coopApp) == vSafe && AchievementSafety.Known(bot, vacApp) == vSafe
				&& AchievementSafety.Known(bot, serviceApp) == vSafe && AchievementSafety.Known(bot, familyApp) == vSafe
				&& AchievementBoost.HuntRefuses(AchievementSafety.Known(bot, familyApp)) == null);

			// ── write boundary + stats_failed_validation parks the whole game ──
			FakeStats stats = new();
			typeof(Bot).GetProperty("Stats", Priv)!.SetValue(bot, stats);
			typeof(Bot).GetProperty(nameof(Bot.SteamId), BindingFlags.Instance | BindingFlags.Public)!.SetValue(bot, 76561198000000002ul);

			Achievement One(uint app, string name, uint stat = 1, int bit = 0) => new() {
				Name = name, Display = name, StatId = stat, Bit = bit, Unlocked = false, Protected = false
			};
			AchievementSet SetOf(uint app, params string[] names) => new() {
				AppId = app, All = [.. names.Select(n => One(app, n))], CrcStats = 123
			};

			const uint writeApp = 4_100_000_010, writeSafeApp = 4_100_000_011, writeVacApp = 4_100_000_012;
			GameCatalog.PutForTests(writeApp, coop);
			GameCatalog.PutForTests(writeSafeApp, plain);
			GameCatalog.PutForTests(writeVacApp, vac);
			foreach (uint app in (uint[]) [writeApp, writeSafeApp, writeVacApp]) {
				byApp[app] = new Library.Entry(app, "Owned " + app, 100, DateTime.UtcNow, 0);
			}

			// All switches off on a fresh bot: no write at all in the co-op game.
			await using Bot offBot = new("coop-optin-off", Fresh());
			typeof(Library).GetProperty(nameof(Library.Ready), BindingFlags.Instance | BindingFlags.Public)!.SetValue(offBot.Library, true);
			((Dictionary<uint, Library.Entry>) typeof(Library).GetField("_byApp", Priv)!.GetValue(offBot.Library)!)[writeApp] =
				new Library.Entry(writeApp, "Owned", 100, DateTime.UtcNow, 0);
			FakeStats offStats = new();
			typeof(Bot).GetProperty("Stats", Priv)!.SetValue(offBot, offStats);
			typeof(Bot).GetProperty(nameof(Bot.SteamId), BindingFlags.Instance | BindingFlags.Public)!.SetValue(offBot, 76561198000000003ul);

			(bool Ok, string Message, int Changed, Achievements.Refusal Refused) offResult =
				await Achievements.SetCheckedAsync(offBot, SetOf(writeApp, "ACH_COOP_1"), [One(writeApp, "ACH_COOP_1")], true);
			Check("coop opt-in: all switches off - SetCheckedAsync writes nothing in the co-op game",
				!offResult.Ok && offResult.Refused == Achievements.Refusal.NotAsked && offStats.Writes == 0);

			// Opt in to co-op: one write happens, Steam puts the stat back (stats_failed_validation).
			bot.Cfg.AllowCoopAchievements = true;
			bot.Cfg.AllowAntiCheatAchievements = false;
			bot.Cfg.AllowServiceAchievements = false;
			bot.Cfg.AllowFamilyAchievements = false;

			(bool Ok, string Message, int Changed, Achievements.Refusal Refused) first =
				await Achievements.SetCheckedAsync(bot, SetOf(writeApp, "ACH_COOP_1"), [One(writeApp, "ACH_COOP_1")], true);
			Check("coop opt-in: AllowCoopAchievements reaches the write gate and reports PutBack on stats_failed_validation",
				!first.Ok && first.Refused == Achievements.Refusal.PutBack && stats.Writes == 1 && Achievements.IsServerRefused(bot, writeApp));

			(bool Ok, string Message, int Changed, Achievements.Refusal Refused) second =
				await Achievements.SetCheckedAsync(bot, SetOf(writeApp, "ACH_COOP_2"), [One(writeApp, "ACH_COOP_2")], true);
			Check("coop opt-in: a validation failure parks the game - no second write happens",
				!second.Ok && second.Refused == Achievements.Refusal.PutBack && stats.Writes == 1 && second.Message.Contains("left alone for a week", StringComparison.Ordinal));

			// Turning switches off does not unpark; turning them on does not unpark either.
			bot.Cfg.AllowCoopAchievements = false;
			await Achievements.SetCheckedAsync(bot, SetOf(writeApp, "ACH_COOP_3"), [One(writeApp, "ACH_COOP_3")], true);
			bot.Cfg.AllowCoopAchievements = true;
			await Achievements.SetCheckedAsync(bot, SetOf(writeApp, "ACH_COOP_4"), [One(writeApp, "ACH_COOP_4")], true);
			Check("coop opt-in: the parked game stays parked when the switches change", stats.Writes == 1 && Achievements.IsServerRefused(bot, writeApp));

			// A plain safe single-player game is parked on validation failure too - regardless of toggles.
			bool plainOk = await Achievements.SetCheckedAsync(bot, SetOf(writeSafeApp, "ACH_PLAIN_1"), [One(writeSafeApp, "ACH_PLAIN_1")], true)
				is { Refused: Achievements.Refusal.PutBack };
			bool plainSecond = await Achievements.SetCheckedAsync(bot, SetOf(writeSafeApp, "ACH_PLAIN_2"), [One(writeSafeApp, "ACH_PLAIN_2")], true)
				is { Ok: false, Refused: Achievements.Refusal.PutBack };
			Check("coop opt-in: stats_failed_validation parks a safe game too, with no second write",
				plainOk && plainSecond && stats.Writes == 2 && Achievements.IsServerRefused(bot, writeSafeApp));

			// Anti-cheat switch allows a VAC game; validation failure still parks it.
			bot.Cfg.AllowAntiCheatAchievements = true;
			bool vacFirst = await Achievements.SetCheckedAsync(bot, SetOf(writeVacApp, "ACH_VAC_1"), [One(writeVacApp, "ACH_VAC_1")], true)
				is { Refused: Achievements.Refusal.PutBack };
			bool vacSecond = await Achievements.SetCheckedAsync(bot, SetOf(writeVacApp, "ACH_VAC_2"), [One(writeVacApp, "ACH_VAC_2")], true)
				is { Ok: false, Refused: Achievements.Refusal.PutBack };
			Check("coop opt-in: AllowAntiCheatAchievements reaches the write gate, and a validation failure parks that game too",
				vacFirst && vacSecond && stats.Writes == 3 && Achievements.IsServerRefused(bot, writeVacApp));

			// ── under-gate race: two callers pass the early check before either has parked ──
			const uint raceApp = 4_100_000_020;
			GameCatalog.PutForTests(raceApp, coop);
			await using Bot raceBot = new("coop-optin-race", Only("AllowCoopAchievements"));
			typeof(Library).GetProperty(nameof(Library.Ready), BindingFlags.Instance | BindingFlags.Public)!.SetValue(raceBot.Library, true);
			((Dictionary<uint, Library.Entry>) typeof(Library).GetField("_byApp", Priv)!.GetValue(raceBot.Library)!)[raceApp] =
				new Library.Entry(raceApp, "Owned", 100, DateTime.UtcNow, 0);
			FakeStats raceStats = new() { BlockFirstStore = true };
			typeof(Bot).GetProperty("Stats", Priv)!.SetValue(raceBot, raceStats);
			typeof(Bot).GetProperty(nameof(Bot.SteamId), BindingFlags.Instance | BindingFlags.Public)!.SetValue(raceBot, 76561198000000004ul);

			SemaphoreSlim raceGate = Achievements.GateOf(raceBot, raceApp);
			// A holds the gate and blocks inside StoreUserStatsAsync, before it can park the game.
			Task<(bool Ok, string Message, int Changed, Achievements.Refusal Refused)> raceA =
				Achievements.SetCheckedAsync(raceBot, SetOf(raceApp, "ACH_RACE_1"), [One(raceApp, "ACH_RACE_1")], true);
			await raceStats.StoreEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
			// B passes the early IsServerRefused check (still false) and CheckAsync, then waits on the gate.
			Task<(bool Ok, string Message, int Changed, Achievements.Refusal Refused)> raceB =
				Achievements.SetCheckedAsync(raceBot, SetOf(raceApp, "ACH_RACE_2"), [One(raceApp, "ACH_RACE_2")], true);
			bool bAtGate = false;
			for (int i = 0; i < 200 && !bAtGate; i++) {
				bAtGate = HasAsyncWaiter(raceGate);
				if (!bAtGate) {
					await Task.Delay(5);
				}
			}
			raceStats.StoreRelease.TrySetResult();
			var results = await Task.WhenAll(raceA, raceB).WaitAsync(TimeSpan.FromSeconds(10));
			var aResult = results[0];
			var bResult = results[1];
			Check("coop opt-in: under-gate recheck stops a second refused store when two callers pass the early check",
				bAtGate && raceStats.Writes == 1 && raceStats.Gets == 1
				&& aResult.Refused == Achievements.Refusal.PutBack
				&& bResult.Ok == false && bResult.Refused == Achievements.Refusal.PutBack
				&& bResult.Message.Contains("left alone for a week", StringComparison.Ordinal)
				&& Achievements.IsServerRefused(raceBot, raceApp),
				$"bAtGate={bAtGate}, stores={raceStats.Writes}, gets={raceStats.Gets}, A={aResult.Refused}, B={bResult.Refused}");

			// ── SettingsCopy classification: risk opt-ins are never copied ──
			Check("coop opt-in: all four switches are in SettingsCopy.KeptAsTheyAre and nowhere else",
				names.All(n => SettingsCopy.KeptAsTheyAre.Contains(n)
					&& !SettingsCopy.CopiedAcross.Contains(n) && !SettingsCopy.NeverCopied.Contains(n)));
			BotConfig copied = SettingsCopy.Build(AllOn(), Fresh(), "copy-target", 0).Result;
			Check("coop opt-in: copying settings from an account with all four on does not enable them on the target",
				!copied.AllowCoopAchievements && !copied.AllowAntiCheatAchievements
				&& !copied.AllowServiceAchievements && !copied.AllowFamilyAchievements);

			// ── translations ──
			List<string> missing = [];
			foreach (string lang in new[] { "de", "es", "fr", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-CN" }) {
				using System.Text.Json.JsonDocument pack = System.Text.Json.JsonDocument.Parse(Src($"wwwroot/lang/{lang}.json"));
				System.Text.Json.JsonElement settings = pack.RootElement.GetProperty("settings"), ui = pack.RootElement.GetProperty("ui");
				if (!ui.TryGetProperty("Earning", out _)) {
					missing.Add(lang + ":ui.Earning");
				}
				foreach (string n in names) {
					if (!settings.TryGetProperty(n, out System.Text.Json.JsonElement entry)
						|| string.IsNullOrWhiteSpace(entry.GetProperty("label").GetString())
						|| string.IsNullOrWhiteSpace(entry.GetProperty("tip").GetString())) {
						missing.Add(lang + ":" + n);
					}
				}
			}
			Check("coop opt-in: the Earning box title and all four names and explanations are translated in every language pack",
				missing.Count == 0, string.Join(", ", missing));
		} finally {
			ConfigStore.UseRoot(realRoot);
			try { Directory.Delete(tmpRoot, true); } catch (IOException) { }
		}
	}

	/// <summary>Whether an async caller is queued on a per-game write gate (SemaphoreSlim's async waiter list).</summary>
	private static bool HasAsyncWaiter(SemaphoreSlim gate) {
		FieldInfo? head = typeof(SemaphoreSlim).GetField("m_asyncHead", BindingFlags.Instance | BindingFlags.NonPublic);
		return head?.GetValue(gate) != null;
	}

	/// <summary>
	/// Fake Steam stats handler: counts reads and writes, answers with stats_failed_validation on every store,
	/// and can hold its first store on a signal so a second caller is deterministically queued on the gate.
	/// </summary>
	private sealed class FakeStats : UserStatsHandler {
		public int Gets;
		public int Writes;
		public bool BlockFirstStore;
		public readonly TaskCompletionSource StoreEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public readonly TaskCompletionSource StoreRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public override Task<CMsgClientGetUserStatsResponse?> GetUserStatsAsync(uint appId, ulong steamId, CancellationToken ct = default) {
			Interlocked.Increment(ref Gets);
			return Task.FromResult<CMsgClientGetUserStatsResponse?>(new CMsgClientGetUserStatsResponse {
				eresult = (int) EResult.OK,
				crc_stats = 123,
				stats = { new CMsgClientGetUserStatsResponse.Stats { stat_id = 1, stat_value = 0 } }
			});
		}

		public override async Task<(EResult Result, IReadOnlyCollection<uint> PutBack)> StoreUserStatsAsync(uint appId, ulong steamId, Dictionary<uint, uint> statValues, uint crcStats, CancellationToken ct = default) {
			if (Interlocked.Increment(ref Writes) == 1 && BlockFirstStore) {
				StoreEntered.TrySetResult();
				await StoreRelease.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
			}

			return (EResult.OK, [.. statValues.Keys]);
		}
	}
}
