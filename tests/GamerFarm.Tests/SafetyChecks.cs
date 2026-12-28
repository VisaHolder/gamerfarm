/// <summary>
/// Safety audit, 2026-12: by default achievements are only ever written in single-player offline games the account owns
/// (never online, anti-cheat or borrowed from the family); a human-mode account plays one game at a time, day and night; and its quiet hours
/// load no inventory page and only a few account-page looks. In a file of its own - the top-level checks are one method
/// big enough already that adding to it makes the compiler struggle.
/// </summary>
static class SafetyChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string SrcS(string rel) => File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");
		GamerFarm.GameCatalog.Facts ReadStore(string json) {
			using System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse(json);
			return GamerFarm.GameCatalog.Read(d.RootElement);
		}

		// What the store said on 2026-12-07 (trimmed to the fields read).
		var cod = ReadStore("""{"type":"game","is_free":false,"ext_user_account_notice":"Activision Account (Supports Linking to Steam Account)","categories":[{"id":2,"description":"Single-player"},{"id":1,"description":"Multi-player"},{"id":49,"description":"PvP"},{"id":36,"description":"Online PvP"},{"id":22,"description":"Steam Achievements"},{"id":35,"description":"In-App Purchases"}],"genres":[{"id":"1","description":"Action"}],"recommendations":{"total":500000}}""");
		var wows = ReadStore("""{"type":"game","is_free":true,"categories":[{"id":1,"description":"Multi-player"},{"id":20,"description":"MMO"},{"id":22,"description":"Steam Achievements"},{"id":35,"description":"In-App Purchases"}],"genres":[{"id":"29","description":"Massively Multiplayer"},{"id":"37","description":"Free To Play"}],"recommendations":{"total":100000}}""");
		var quarry = ReadStore("""{"type":"game","is_free":false,"categories":[{"id":2,"description":"Single-player"},{"id":1,"description":"Multi-player"},{"id":9,"description":"Co-op"},{"id":24,"description":"Shared/Split Screen"},{"id":22,"description":"Steam Achievements"}],"genres":[{"id":"25","description":"Adventure"}],"recommendations":{"total":20000}}""");
		var portal = ReadStore("""{"type":"game","is_free":false,"categories":[{"id":2,"description":"Single-player"},{"id":22,"description":"Steam Achievements"},{"id":62,"description":"Family Sharing"}],"genres":[{"id":"1","description":"Action"}],"recommendations":{"total":90000}}""");
		var tf2 = ReadStore("""{"type":"game","is_free":true,"categories":[{"id":1,"description":"Multi-player"},{"id":8,"description":"Valve Anti-Cheat enabled"},{"id":22,"description":"Steam Achievements"}],"genres":[{"id":"37","description":"Free To Play"}]}""");
		var splitOnly = ReadStore("""{"type":"game","categories":[{"id":2,"description":"Single-player"},{"id":24,"description":"Shared/Split Screen"},{"id":22,"description":"Steam Achievements"}]}""");
		Check("safety: Call of Duty is online (multiplayer, in-game shop, Activision account)", cod.Online && cod.Multi && cod.Service && cod.Single);
		Check("safety: World of Warships is online (MMO, free to play)", wows.Online && wows.Service && !wows.Single);
		Check("safety: The Quarry has online co-op - left alone", quarry.Online && quarry.Multi && !quarry.AntiCheat);
		Check("safety: Team Fortress 2 has Valve Anti-Cheat", tf2.AntiCheat && tf2.Online);
		Check("safety: Portal is a single-player game with nothing online", portal is { IsGame: true, Single: true, Achievements: true, Online: false, Reviews: 90000 });
		Check("safety: local split screen alone isn't online", !splitOnly.Online && splitOnly.Single);

		var safeV = GamerFarm.Core.AchievementSafety.Verdict.Safe;
		Check("safety: owned single-player offline game - safe", GamerFarm.Core.AchievementSafety.Judge(portal, false) == safeV);
		Check("safety: the same game borrowed from the family - never", GamerFarm.Core.AchievementSafety.Judge(portal, true) == GamerFarm.Core.AchievementSafety.Verdict.Borrowed);
		Check("safety: the library not read yet - not yet", GamerFarm.Core.AchievementSafety.Judge(portal, null) == GamerFarm.Core.AchievementSafety.Verdict.NoLibrary);
		Check("safety: the store not answered - not yet", GamerFarm.Core.AchievementSafety.Judge(null, false) == GamerFarm.Core.AchievementSafety.Verdict.Unknown);
		Check("safety: anti-cheat, online service, multiplayer - never, owned or not",
			GamerFarm.Core.AchievementSafety.Judge(tf2, false) == GamerFarm.Core.AchievementSafety.Verdict.AntiCheat
			&& GamerFarm.Core.AchievementSafety.Judge(cod, false) == GamerFarm.Core.AchievementSafety.Verdict.Service
			&& GamerFarm.Core.AchievementSafety.Judge(wows, false) == GamerFarm.Core.AchievementSafety.Verdict.Service
			&& GamerFarm.Core.AchievementSafety.Judge(quarry, false) == GamerFarm.Core.AchievementSafety.Verdict.Multiplayer);
		Check("safety: every refusal says why, a safe game says nothing",
			Enum.GetValues<GamerFarm.Core.AchievementSafety.Verdict>().All(v => (v == safeV) == GamerFarm.Core.AchievementSafety.Why(v).IsEmpty));

		// By default the hunter refuses an online or borrowed game; one not looked up yet is left to the pacer's own look.
		Check("safety: the hunt refuses borrowed, anti-cheat and online games, waits on unknown ones",
			GamerFarm.Modules.AchievementBoost.HuntRefuses(GamerFarm.Core.AchievementSafety.Verdict.Borrowed) != null
			&& GamerFarm.Modules.AchievementBoost.HuntRefuses(GamerFarm.Core.AchievementSafety.Verdict.AntiCheat) != null
			&& GamerFarm.Modules.AchievementBoost.HuntRefuses(GamerFarm.Core.AchievementSafety.Verdict.Service) != null
			&& GamerFarm.Modules.AchievementBoost.HuntRefuses(GamerFarm.Core.AchievementSafety.Verdict.Multiplayer) != null
			&& GamerFarm.Modules.AchievementBoost.HuntRefuses(safeV) == null
			&& GamerFarm.Modules.AchievementBoost.HuntRefuses(GamerFarm.Core.AchievementSafety.Verdict.Unknown) == null);

		GamerFarm.GameCatalog.PutForTests(4_000_000_001, cod);
		GamerFarm.GameCatalog.PutForTests(4_000_000_002, portal);
		Check("safety: the hunt's store test turns an online single-player game down",
			await GamerFarm.GameCatalog.IsHuntableAsync(4_000_000_001, 0, CancellationToken.None) == false
			&& await GamerFarm.GameCatalog.IsHuntableAsync(4_000_000_002, 0, CancellationToken.None) == true);

		string ach = SrcS("Core/Achievements.cs"), pacer = SrcS("Modules/AchievementPacer.cs"), boost = SrcS("Modules/AchievementBoost.cs"), ue = SrcS("Core/UnlockEverything.cs");
		Check("safety: every achievement write (pacer, hunt, 'cheevo', unlock everything) is checked first - unlocking only",
			ach.Contains("if (unlock && (await AchievementSafety.CheckAsync(bot, set.AppId, ct).ConfigureAwait(false) is var verdict and not AchievementSafety.Verdict.Safe)) {", StringComparison.Ordinal)
			&& ach.IndexOf("AchievementSafety.CheckAsync", StringComparison.Ordinal) < ach.IndexOf("SemaphoreSlim gate = GateOf(bot, set.AppId);", StringComparison.Ordinal));
		Check("safety: the pacer only counts and unlocks in safe games",
			pacer.Contains("(running, uint leftAlone, AchievementSafety.Verdict leftWhy) = await SafeOnlyAsync(running, ct).ConfigureAwait(false);", StringComparison.Ordinal)
			&& pacer.IndexOf("await SafeOnlyAsync(running, ct)", StringComparison.Ordinal) < pacer.IndexOf("foreach (uint app in running) {\n\t\t\tGameState g = StateFor(app);", StringComparison.Ordinal));
		Check("safety: the hunt never looks at borrowed games unless family risk is opted into, and its targets pass the same test",
			boost.Contains(".Where(g => (!g.Shared || (grind && Bot.Cfg.AllowFamilyAchievements)) && (!Bot.Cfg.BoostOnlyPlayedGames || (g.MinutesPlayed > 0)))", StringComparison.Ordinal)
			&& boost.Contains("&& (HuntRefuses(AchievementSafety.Known(Bot, app)) == null)", StringComparison.Ordinal));
		Check("safety: unlock everything skips online, anti-cheat and borrowed games",
			ue.Contains("if (await AchievementSafety.CheckAsync(bot, app, CancellationToken.None).ConfigureAwait(false) != AchievementSafety.Verdict.Safe) {", StringComparison.Ordinal));

		// One game at a time on a human-mode account, whatever asks.
		Check("one game: a human-mode account plays only the first of several", GamerFarm.Core.Bot.OneAtATime(true, [730, 440, 400]).SequenceEqual([730u]));
		Check("one game: one, or none, goes through as it is", GamerFarm.Core.Bot.OneAtATime(true, [730]).SequenceEqual([730u]) && GamerFarm.Core.Bot.OneAtATime(true, []).Count == 0);
		Check("one game: a robot account is untouched", GamerFarm.Core.Bot.OneAtATime(false, [730, 440, 400]).SequenceEqual([730u, 440u, 400u]));
		Check("one game: the night banks one game", GamerFarm.Modules.HumanMode.NightAtOnce == 1
			&& SrcS("Modules/HumanMode.cs").Contains("return games.Count > NightAtOnce ? games[..NightAtOnce] : games;", StringComparison.Ordinal));
		Check("one game: games-played goes through the cap", SrcS("Core/Bot.cs").Contains("List<uint> apps = OneAtATime(Cfg.LegitMode, appIds.Distinct().Where(static a => a != 0).ToList());", StringComparison.Ordinal));
		Check("one game: building playtime on a human-mode account is one game, night too",
			SrcS("Modules/CardFarmer.cs").Contains("bool oneAtATime = FarmsInHumanDay || Bot.HumanOwned || Bot.Cfg.LegitMode;", StringComparison.Ordinal));

		// Quiet hours: no inventory page, and the account pages only every 3-5 hours.
		DateTime qn = new(2026, 12, 7, 4, 0, 0, DateTimeKind.Utc);
		Check("quiet: awake, scam watch looks on its own clock", GamerFarm.Modules.ScamWatch.LookNow(false, qn.AddMinutes(-1), TimeSpan.FromHours(4), qn));
		Check("quiet: asleep, not 45 minutes after the last look", !GamerFarm.Modules.ScamWatch.LookNow(true, qn.AddMinutes(-45), TimeSpan.FromHours(4), qn));
		Check("quiet: asleep, once the 3-5 hours are up", GamerFarm.Modules.ScamWatch.LookNow(true, qn.AddHours(-4), TimeSpan.FromHours(4), qn)
			&& GamerFarm.Modules.ScamWatch.LookNow(true, DateTime.MinValue, TimeSpan.FromHours(4), qn));
		Check("quiet: a human-mode account's scam watch looks only while it's up - after getting up, then every few hours",
			!GamerFarm.Modules.ScamWatch.HumanLookNow(false, true, DateTime.MinValue, TimeSpan.FromHours(4), qn)
			&& GamerFarm.Modules.ScamWatch.HumanLookNow(true, true, qn.AddMinutes(-5), TimeSpan.FromHours(4), qn)
			&& !GamerFarm.Modules.ScamWatch.HumanLookNow(true, false, qn.AddHours(-2), TimeSpan.FromHours(4), qn)
			&& GamerFarm.Modules.ScamWatch.HumanLookNow(true, false, qn.AddHours(-5), TimeSpan.FromHours(4), qn));
		Check("add-ons: what acts on Steam is told apart from what only reads",
			GamerFarm.Plugins.Host.ActsOnSteam("trade", ["trade", "accept", "new", "1"]) && !GamerFarm.Plugins.Host.ActsOnSteam("offers", ["offers", "new"])
			&& GamerFarm.Plugins.Host.ActsOnSteam("redeem", ["redeem", "new", "KEY"]) && !GamerFarm.Plugins.Host.ActsOnSteam("sell", ["sell", "new", "preview"])
			&& !GamerFarm.Plugins.Host.ActsOnSteam("persona", ["persona", "new"]) && GamerFarm.Plugins.Host.ActsOnSteam("booster", ["booster", "new", "440"])
			&& !GamerFarm.Plugins.Host.ActsOnSteam("booster", ["booster", "plan", "new"]));
		Check("quiet: the inventory page waits until a human-mode account is up and settled in",
			SrcS("Modules/Upkeep.cs").Contains("if (HumanMode.UpFor(Bot)) {\n\t\t\t\t\t\tawait Bot.Inventory.RefreshIfStaleAsync(", StringComparison.Ordinal));
		Check("quiet: the library waits out a human-mode account's quiet hours",
			SrcS("Modules/Upkeep.cs").Contains("if (!HumanMode.QuietHours(Bot)) {\n\t\t\t\t\t\tawait Bot.Library.RefreshIfStaleAsync(", StringComparison.Ordinal));
		var robotQuiet = new GamerFarm.Config.BotConfig { LegitMode = false };
		Check("quiet: never quiet without human mode", !GamerFarm.Modules.HumanMode.QuietHours(new GamerFarm.Core.Bot("quiet-robot", robotQuiet)));
	}
}
