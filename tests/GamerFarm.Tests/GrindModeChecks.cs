using System.Text.Json;
using GamerFarm;
using GamerFarm.Config;
using GamerFarm.Core;
using GamerFarm.Modules;

/// <summary>
/// "Grind all matching games": a default-off per-account mode that lets the "all single-player" hunt discover and earn in
/// every owned game matching the achievement settings, while the four per-risk opt-ins still govern risky verdicts.
/// </summary>
static class GrindModeChecks {
	private const uint TestApp = 4_000_000_111;

	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		// ── default, settings shape, copy safety, translations ──
		BotConfig off = new();
		Check("grind mode: default off, and only active with 'all single-player' hunt",
			!off.AchievementGrindMode && !AchievementSafety.GrindAll(off)
			&& !AchievementSafety.GrindAll(new BotConfig { AchievementGrindMode = true, AchievementBoost = 0 })
			&& !AchievementSafety.GrindAll(new BotConfig { AchievementGrindMode = true, AchievementBoost = 1 })
			&& AchievementSafety.GrindAll(new BotConfig { AchievementGrindMode = true, AchievementBoost = 2 }));
		Check("grind mode: advanced Boost setting shown with 'all single-player', with explicit risk warning",
			Settings.FindBot("AchievementGrindMode") is { Kind: SettingKind.Bool, Advanced: true, Group: "Boost", ShowWhen: "AchievementBoost=2" }
			&& Settings.FindBot("AchievementGrindMode")!.Tooltip.Contains("Off by default", StringComparison.Ordinal)
			&& Settings.FindBot("AchievementGrindMode")!.Tooltip.Contains("stats_failed_validation", StringComparison.Ordinal)
			&& Settings.FindBot("AchievementGrindMode")!.Tooltip.Contains("Allow achievements in safe co-op games", StringComparison.Ordinal));
		Check("grind mode: kept as the account has it when copying settings",
			SettingsCopy.KeptAsTheyAre.Contains(nameof(BotConfig.AchievementGrindMode))
			&& !SettingsCopy.CopiedAcross.Contains(nameof(BotConfig.AchievementGrindMode))
			&& !SettingsCopy.NeverCopied.Contains(nameof(BotConfig.AchievementGrindMode)));

		List<string> missing = [];
		string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");

		foreach (string lang in new[] { "de", "es", "fr", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-CN" }) {
			using JsonDocument pack = JsonDocument.Parse(File.ReadAllText(Path.Combine(src, "wwwroot", "lang", lang + ".json")));
			JsonElement settings = pack.RootElement.GetProperty("settings"), ui = pack.RootElement.GetProperty("ui");

			if (!settings.TryGetProperty("AchievementGrindMode", out JsonElement entry)
				|| string.IsNullOrWhiteSpace(entry.GetProperty("label").GetString())
				|| string.IsNullOrWhiteSpace(entry.GetProperty("tip").GetString())
				|| !ui.TryGetProperty("all matching games", out _)) {
				missing.Add(lang);
			}
		}

		Check("grind mode: label, explanation and plan mode translated in every language pack", missing.Count == 0, string.Join(", ", missing));

		// ── Verify safety boundary ──
		GameCatalog.Facts noSingle = new(true, false, true, 500);
		GameCatalog.Facts pureOnline = new(true, false, true, 50000, Multi: true, AntiCheat: true, Service: true);
		GameCatalog.Facts notGame = new(false, false, false, 0);
		BotConfig grind = new() { AchievementBoost = 2, AchievementGrindMode = true };
		BotConfig WithRisks(bool coop = false, bool antiCheat = false, bool service = false, bool family = false) => new() {
			AchievementBoost = 2, AchievementGrindMode = true,
			AllowCoopAchievements = coop, AllowAntiCheatAchievements = antiCheat,
			AllowServiceAchievements = service, AllowFamilyAchievements = family
		};

		Check("grind mode: strict Judge still refuses no-single-player games",
			AchievementSafety.Judge(noSingle, false) == AchievementSafety.Verdict.NotSingle);
		Check("grind mode: lifts only NotSingle in the write decision",
			AchievementSafety.Decide(off, noSingle, false) == AchievementSafety.Verdict.NotSingle
			&& AchievementSafety.Decide(grind, noSingle, false) == AchievementSafety.Verdict.Safe
			&& AchievementSafety.Decide(grind, pureOnline, false) == AchievementSafety.Verdict.AntiCheat);
		Check("grind mode: the four risk switches and the factual hard blocks still stand",
			AchievementSafety.Decide(WithRisks(antiCheat: true), pureOnline, false) == AchievementSafety.Verdict.Service
			&& AchievementSafety.Decide(WithRisks(antiCheat: true, service: true), pureOnline, false) == AchievementSafety.Verdict.Multiplayer
			&& AchievementSafety.Decide(WithRisks(coop: true, antiCheat: true, service: true), pureOnline, false) == AchievementSafety.Verdict.Safe
			&& AchievementSafety.Decide(grind, null, false) == AchievementSafety.Verdict.Unknown
			&& AchievementSafety.Decide(grind, notGame, false) == AchievementSafety.Verdict.NotAGame
			&& AchievementSafety.Decide(grind, noSingle, null) == AchievementSafety.Verdict.NoLibrary);
		Check("grind mode: family risk switch still governs borrowed games",
			AchievementSafety.Decide(grind, noSingle, true) == AchievementSafety.Verdict.Borrowed
			&& AchievementSafety.Decide(WithRisks(family: true), noSingle, true) == AchievementSafety.Verdict.Safe);

		// ── Discovery ──
		GameCatalog.PutForTests(TestApp, pureOnline);
		bool? strict = await GameCatalog.IsHuntableAsync(TestApp, 0, CancellationToken.None);
		bool? broaden = await GameCatalog.IsHuntableAsync(TestApp, 0, CancellationToken.None, allowOnline: true);
		GameCatalog.PutForTests(TestApp + 1, notGame);
		bool? dlc = await GameCatalog.IsHuntableAsync(TestApp + 1, 0, CancellationToken.None, allowOnline: true);

		Check("grind mode: discovery accepts an online game with achievements and reviews, still rejects DLC/tools",
			strict == false && broaden == true && dlc == false);

		// ── HuntRefuses (what the target list and 'hunt' explanation see) ──
		Check("grind mode: the hunt accepts a no-single-player game and still refuses unopted risks",
			AchievementBoost.HuntRefuses(AchievementSafety.Decide(grind, noSingle, false)) == null
			&& AchievementBoost.HuntRefuses(AchievementSafety.Decide(grind, pureOnline, false)) != null
			&& AchievementBoost.HuntRefuses(AchievementSafety.Decide(WithRisks(coop: true, antiCheat: true, service: true), pureOnline, false)) == null);

		// ── source invariants ──
		string safety = File.ReadAllText(Path.Combine(src, "Core", "AchievementSafety.cs"));
		string boost = File.ReadAllText(Path.Combine(src, "Modules", "AchievementBoost.cs"));
		string catalog = File.ReadAllText(Path.Combine(src, "GameCatalog.cs"));

		Check("grind mode: Judge untouched, Decide gates NotSingle on GrindAll, discovery passes grind through",
			safety.Contains("if (!facts.Single && !GrindAll(cfg)) {", StringComparison.Ordinal)
			&& boost.Contains("bool grind = AchievementSafety.GrindAll(Bot.Cfg);", StringComparison.Ordinal)
			&& boost.Contains("GameCatalog.IsHuntableAsync(game.AppId, Bot.Cfg.BoostMinReviews, ct, grind)", StringComparison.Ordinal)
			&& boost.Contains("{ Single: false } when !AchievementSafety.GrindAll(Bot.Cfg) => \"no single-player mode\",", StringComparison.Ordinal)
			&& catalog.Contains("&& (allowOnline || (facts.Single && !facts.Online));", StringComparison.Ordinal));
	}
}
