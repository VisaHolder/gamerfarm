namespace GamerFarm.Core;

/// <summary>
/// Which games an achievement may ever be written in - by the pacer, the hunter, a typed 'cheevo' or unlock-everything.
/// </summary>
/// <remarks>
/// An allow list, not a block list: by default a game qualifies only when the store says it is a single-player game and nothing
/// about it is online. Anything else - multiplayer or co-op of any kind, Valve Anti-Cheat, free to play, an MMO,
/// in-app purchases, a publisher account it signs in to - is left alone, and so is a game the store hasn't answered for.
///
/// Why: in an online game the achievements are the game's servers' business. Call of Duty (Ricochet), anything with
/// EasyAntiCheat or BattlEye, World of Warships and the like keep their own records of what was played, and an
/// achievement written from outside with no match behind it is exactly what their checks look for - the publisher's ban,
/// not Valve's, and no appeal. Steam itself turned several Call of Duty writes down (InvalidParam) on reap's account in
/// December 2026: refused writes to a protected game are a record too. A single-player game with no servers has nobody
/// to disagree.
///
/// And never in a game borrowed from the Steam Family. Steam's own rules put what a borrower does in a shared game on the
/// lender as well (a VAC ban in a borrowed game reaches the owner, and cheating with a shared library can cost the owner
/// Family sharing), so a write there risks somebody else's account, who never agreed to it.
///
/// <see cref="Judge"/> is the strict store verdict and never changes. <see cref="Decide"/> is the write-boundary decision:
/// it applies only the per-account risk switches that are on, one per risk, all off by default. Unknown (store hasn't
/// answered), NotAGame, NoLibrary and any game whose required facts are missing are hard blocks and can never be opted
/// into; NotSingle is too unless the hunter's grind-everything mode (<see cref="GrindAll"/>) is on. A server-validation
/// refusal (stats_failed_validation) parks the whole game whatever the switches say.
/// </remarks>
public static class AchievementSafety {
	public enum Verdict {
		Safe,
		Unknown,      // the store hasn't answered for it yet - asked again later, nothing written meanwhile
		NotAGame,
		NotSingle,
		AntiCheat,
		Service,
		Multiplayer,
		Borrowed,
		NoLibrary     // which games are borrowed isn't known yet
	}

	/// <summary>The strict decision from what the store says and whether the game is borrowed (null: not known yet).</summary>
	internal static Verdict Judge(GameCatalog.Facts? facts, bool? borrowed) {
		if (facts == null) {
			return Verdict.Unknown;
		}

		if (facts.AntiCheat) {
			return Verdict.AntiCheat;
		}

		if (facts.Service) {
			return Verdict.Service;
		}

		if (facts.Multi) {
			return Verdict.Multiplayer;
		}

		if (!facts.IsGame) {
			return Verdict.NotAGame;
		}

		if (!facts.Single) {
			return Verdict.NotSingle;
		}

		return borrowed switch {
			null => Verdict.NoLibrary,
			true => Verdict.Borrowed,
			false => Verdict.Safe
		};
	}

	/// <summary>Whether this account has opted into the grind-everything hunt mode (default off).</summary>
	internal static bool GrindAll(Config.BotConfig cfg) => cfg.AchievementBoost == 2 && cfg.AchievementGrindMode;

	/// <summary>
	/// The write-boundary decision: <see cref="Judge"/> with only the enabled per-risk opt-ins applied.
	///
	/// With every switch off this is exactly <see cref="Judge"/>. Each switch lifts only its own risk and no other:
	/// anti-cheat, online service, co-op/multiplayer and family borrowing all have to be accepted separately, so a game
	/// with two risks needs both. Unknown, NotAGame, NotSingle and NoLibrary (and any missing fact) are never lifted.
	/// Grind mode (<see cref="GrindAll"/>) additionally lifts NotSingle so the hunter can earn in games with no
	/// single-player mode; the four risk switches still govern every risky verdict.
	/// </summary>
	public static Verdict Decide(Config.BotConfig cfg, GameCatalog.Facts? facts, bool? borrowed) {
		if (facts == null) {
			return Verdict.Unknown;
		}

		if (facts.AntiCheat && !cfg.AllowAntiCheatAchievements) {
			return Verdict.AntiCheat;
		}

		if (facts.Service && !cfg.AllowServiceAchievements) {
			return Verdict.Service;
		}

		if (facts.Multi && !cfg.AllowCoopAchievements) {
			return Verdict.Multiplayer;
		}

		if (!facts.IsGame) {
			return Verdict.NotAGame;
		}

		if (!facts.Single && !GrindAll(cfg)) {
			return Verdict.NotSingle;
		}

		return borrowed switch {
			null => Verdict.NoLibrary,
			true => cfg.AllowFamilyAchievements ? Verdict.Safe : Verdict.Borrowed,
			false => Verdict.Safe
		};
	}

	/// <summary>Whether a write is allowed under <paramref name="cfg"/> for these facts.</summary>
	public static bool Allow(Config.BotConfig cfg, GameCatalog.Facts? facts, bool? borrowed) =>
		Decide(cfg, facts, borrowed) == Verdict.Safe;

	/// <summary>Borrowed from the family: true/false, or null while the library hasn't been read.</summary>
	internal static bool? Borrowed(Bot bot, uint app) => !bot.Library.Ready ? null : bot.Library.Find(app)?.Shared ?? false;

	/// <summary>The decision from what is already known about this bot - no store call (for a typed command or a target list).</summary>
	public static Verdict Known(Bot bot, uint app) => Decide(bot.Cfg, GameCatalog.Known(app), Borrowed(bot, app));

	/// <summary>Asks the store if it has to (once per game, cached for good), then applies the write-boundary decision.</summary>
	public static async Task<Verdict> CheckAsync(Bot bot, uint app, CancellationToken ct) =>
		Decide(bot.Cfg, await GameCatalog.LookUpAsync(app, ct).ConfigureAwait(false), Borrowed(bot, app));

	/// <summary>Why a game is left alone, in plain words - empty for a safe one.</summary>
	public static Said Why(Verdict v) => v switch {
		Verdict.Unknown => new Said("the store hasn't answered yet"),
		Verdict.NotAGame => new Said("not a game (DLC, demo, soundtrack or tool)"),
		Verdict.NotSingle => new Said("no single-player mode"),
		Verdict.AntiCheat => new Said("it has anti-cheat - its achievements are left alone"),
		Verdict.Service => new Said("an online game (free to play, an MMO, in-game shop or a publisher account) - its achievements are left alone"),
		Verdict.Multiplayer => new Said("it has multiplayer or co-op - its achievements are left alone"),
		Verdict.Borrowed => new Said("borrowed from your Steam Family - achievements only in games this account owns"),
		Verdict.NoLibrary => new Said("waiting for this account's library"),
		_ => default
	};
}
