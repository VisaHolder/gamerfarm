using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using GamerFarm.Config;
using GamerFarm.Core;

namespace GamerFarm.Modules;

/// <summary>
/// The Steam Replay pages. Pure - no network, no clock of its own - so the checks can feed it saved pages.
/// </summary>
/// <remarks>
/// Viewing this account's Replay for a year is what grants that year's Replay badge. The page is
/// <c>/replay/my/{year}</c> on the store, and a session that isn't signed in is sent to the sign-in page instead. Steam
/// puts the Replay out in December; before December the latest one is the previous year's.
/// </remarks>
public static class ReplayPages {
	/// <summary>The path of a year's Replay page.</summary>
	public static string PathFor(int year) => $"/replay/my/{year}";

	/// <summary>
	/// The latest Replay: this year's from December on, last year's before that. Only the latest is ever looked at - an
	/// older year is not what the badge is about.
	/// </summary>
	public static int YearFor(DateTime nowUtc) => nowUtc.Month >= 12 ? nowUtc.Year : nowUtc.Year - 1;

	/// <summary>
	/// Whether the page is Steam's sign-in page: a session problem, not a missing Replay. A Replay page signed out has
	/// sign-in links in its header too, so only the page itself counts - its title, its route, its sign-in form.
	/// </summary>
	public static bool IsLogin(string? html) {
		if (string.IsNullOrEmpty(html)) {
			return false;
		}

		string title = Title(html);

		return title.Equals("Sign In", StringComparison.OrdinalIgnoreCase)
			|| html.Contains("\"route\":\"/login\"", StringComparison.Ordinal)
			|| html.Contains("id=\"login_form\"", StringComparison.OrdinalIgnoreCase)
			|| html.Contains("action=\"https://login.steampowered.com", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Whether the page is that year's Replay - the page that gives the badge. Its title reads
	/// "&lt;name&gt;'s STEAM REPLAY {year}"; a year Steam doesn't have yet is another page (an error page, or an older
	/// Replay), and is not taken for it.
	/// </summary>
	public static bool HasReplay(string? html, int year) {
		if (string.IsNullOrEmpty(html) || IsLogin(html)) {
			return false;
		}

		string title = Title(html);

		return Regex.IsMatch(title, $@"STEAM\s+REPLAY\s+{year}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
	}

	/// <summary>The page's title, decoded, or empty.</summary>
	private static string Title(string html) {
		Match m = Regex.Match(html, "<title[^>]*>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : "";
	}
}

/// <summary>What the Replay claim needs from Steam - one store page. The module's comes from the account; the checks' is a fake.</summary>
public interface IReplayWeb {
	/// <summary>A store page by its path, e.g. "/replay/my/2026". Null when it didn't load.</summary>
	Task<string?> PageAsync(string path, CancellationToken ct);
}

/// <summary>The account's own web session.</summary>
internal sealed class BotReplayWeb(Bot bot) : IReplayWeb {
	public Task<string?> PageAsync(string path, CancellationToken ct) => bot.Web.GetAsync(new Uri(WebSession.Store, path), ct);
}

/// <summary>
/// Whether an account may look now: signed in, its web session ready, not paused, and - on a human-mode account - its
/// day's gate open. The same four checks EventItems makes around a claim.
/// </summary>
public readonly record struct ReplayConditions(bool Online, bool WebReady, bool Paused, bool GateOpen) {
	public bool MayLook => Online && WebReady && !Paused && GateOpen;
}

/// <summary>What one look at the Replay page came to.</summary>
public enum ReplayOutcome {
	/// <summary>Steam events or the Replay setting is off.</summary>
	Off,
	/// <summary>The account isn't ready to look (signed out, web session not ready, paused, human-mode gate shut).</summary>
	Waiting,
	/// <summary>This year's badge is already claimed - nothing was asked.</summary>
	Done,
	/// <summary>The Replay page was there: the badge is claimed.</summary>
	Claimed,
	/// <summary>The page had no Replay for the year yet - not out, looked at again later.</summary>
	NotOut,
	/// <summary>Steam showed the sign-in page: the web session isn't signed in. Not marked done; tried again later.</summary>
	SignIn,
	/// <summary>Steam didn't answer, or the claim couldn't be saved: tried again later.</summary>
	Failed
}

/// <summary>
/// The year whose Replay badge was claimed, kept in state/replay-&lt;account&gt;.json: one claim a year, however often
/// gamer.farm restarts. A newer year than the one kept is tried (a new Replay is out); the same or an older one waits.
/// </summary>
public sealed class ReplayLedger(string path) {
	private sealed record Saved(int Year, DateTime At);

	/// <summary>The year already claimed, or null when none was (or the file couldn't be read).</summary>
	public int? Year { get; private set; }

	/// <summary>When it was claimed, for the report.</summary>
	public DateTime? At { get; private set; }

	public static ReplayLedger Load(string path) {
		ReplayLedger ledger = new(path);

		try {
			if (File.Exists(path) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is { } saved) {
				ledger.Year = saved.Year;
				ledger.At = saved.At;
			}
		} catch (Exception) {
			// An unreadable record is no record: the page is looked at again, which costs one visit.
		}

		return ledger;
	}

	/// <summary>Keeps the year as claimed. False when it couldn't be saved - the page was still viewed, but it's tried again.</summary>
	public bool Mark(int year, DateTime atUtc) {
		try {
			if (Path.GetDirectoryName(path) is { Length: > 0 } dir) {
				Directory.CreateDirectory(dir);
			}

			AtomicFile.Write(path, JsonSerializer.Serialize(new Saved(year, atUtc)));
			Year = year;
			At = atUtc;

			return true;
		} catch (Exception) {
			return false;
		}
	}
}

/// <summary>
/// The Steam Replay claim for one account: at most one look a day at the latest Replay's page, the year kept once
/// claimed. Everything it decides goes through here; the module only adds the timing.
/// </summary>
public sealed class ReplayEngine(IReplayWeb web, Func<BotConfig> cfg, ReplayLedger ledger) {
	/// <summary>The year the last look was about.</summary>
	public int LookedYear { get; private set; }

	/// <summary>When it last ran - a look that waited counts too.</summary>
	public DateTime LookedAt { get; private set; } = DateTime.MinValue;

	/// <summary>What the last look came to.</summary>
	public ReplayOutcome Last { get; private set; }

	/// <summary>The year whose badge is claimed, or null.</summary>
	public int? DoneYear => ledger.Year;

	/// <summary>When that badge was claimed, or null.</summary>
	public DateTime? DoneAt => ledger.At;

	/// <summary>
	/// One look: off when the switches are, done when the year is already claimed, waiting when the account isn't ready,
	/// otherwise the year's Replay page is read and the year kept when it was the Replay.
	/// </summary>
	public async Task<ReplayOutcome> LookAsync(DateTime nowUtc, ReplayConditions conditions, CancellationToken ct) {
		BotConfig c = cfg();
		int year = ReplayPages.YearFor(nowUtc);
		LookedYear = year;
		LookedAt = nowUtc;

		if (!c.SaleEvents || !c.ClaimReplayBadge) {
			return Last = ReplayOutcome.Off;
		}

		if (ledger.Year >= year) {
			return Last = ReplayOutcome.Done;
		}

		if (!conditions.MayLook) {
			return Last = ReplayOutcome.Waiting;
		}

		return Last = await ClaimAsync(year, nowUtc, ct).ConfigureAwait(false);
	}

	/// <summary>
	/// The user asked for it now ('freeitems'): the switches and the gate don't stand in the way, the year's record does.
	/// </summary>
	public async Task<ReplayOutcome> TryNowAsync(DateTime nowUtc, CancellationToken ct) {
		int year = ReplayPages.YearFor(nowUtc);
		LookedYear = year;
		LookedAt = nowUtc;

		return Last = ledger.Year >= year ? ReplayOutcome.Done : await ClaimAsync(year, nowUtc, ct).ConfigureAwait(false);
	}

	private async Task<ReplayOutcome> ClaimAsync(int year, DateTime nowUtc, CancellationToken ct) {
		string? page;

		try {
			page = await web.PageAsync(ReplayPages.PathFor(year), ct).ConfigureAwait(false);
		} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
			throw;
		} catch (Exception) {
			return ReplayOutcome.Failed;
		}

		if (page == null) {
			return ReplayOutcome.Failed;
		}

		if (ReplayPages.IsLogin(page)) {
			return ReplayOutcome.SignIn;
		}

		if (!ReplayPages.HasReplay(page, year)) {
			return ReplayOutcome.NotOut;
		}

		return ledger.Mark(year, nowUtc) ? ReplayOutcome.Claimed : ReplayOutcome.Failed;
	}
}

/// <summary>
/// The Steam Replay badge for one account: once the year's Replay is out, views its page - which is what Steam gives the
/// badge for - at most once a day, and keeps the year in state/replay-&lt;account&gt;.json so it never happens twice.
/// </summary>
/// <remarks>
/// Under the "Sale events" settings, like the sticker and the queue: it is one of the free things Steam hands out
/// around its winter event. A human-mode account does it inside its own day, through the same gate as the sticker
/// (<see cref="HumanGate.OwnDay"/>); a robot does it straight away. Only the latest Replay is ever looked at.
/// </remarks>
public sealed class ReplayBadge : BotModule {
	private const string Indent = "  ";

	private readonly ReplayLedger _ledger;
	private readonly ReplayEngine _engine;

	/// <summary>One look at a time, from the loop or 'freeitems' - two would both see the year unclaimed and ask twice.</summary>
	private readonly SemaphoreSlim _busy = new(1, 1);

	private HumanGate? _gate;
	private DateTime _nextLook = DateTime.MinValue;
	private Said _status = new("");

	public ReplayBadge(Bot bot) : base(bot) {
		_ledger = ReplayLedger.Load(Path.Combine(ConfigStore.ConfigDir, "state", $"replay-{bot.Name}.json"));
		_engine = new ReplayEngine(new BotReplayWeb(bot), () => bot.Cfg, _ledger);
	}

	public override string Name => "steam replay";

	public override string Status => Bot.Cfg.SaleEvents && Bot.Cfg.ClaimReplayBadge ? _status : "";

	/// <summary>The four checks around a look, as the loop sees them.</summary>
	private ReplayConditions Conditions() => new(Bot.IsOnline, Bot.Web.Ready, Bot.Paused, _gate?.Open ?? false);

	private async Task<T> OneAtATimeAsync<T>(Func<Task<T>> work, CancellationToken ct) {
		await _busy.WaitAsync(ct).ConfigureAwait(false);

		try {
			return await work().ConfigureAwait(false);
		} finally {
			_busy.Release();
		}
	}

	protected override async Task RunAsync(CancellationToken ct) {
		// Not in the first minutes after signing in, with everything else.
		if (!await Sleep(Rng.Minutes(2, 6), ct).ConfigureAwait(false)) {
			return;
		}

		while (!ct.IsCancellationRequested) {
			try {
				_gate ??= HumanGate.OwnDay(Bot);

				if (DateTime.UtcNow >= _nextLook) {
					ReplayOutcome outcome = await OneAtATimeAsync(() => _engine.LookAsync(DateTime.UtcNow, Conditions(), ct), ct).ConfigureAwait(false);

					Say(outcome);

					// A look that waited (gate shut, account not ready) is not a look used up: it goes again as soon
					// as the account is.
					if (outcome is not (ReplayOutcome.Waiting or ReplayOutcome.Off)) {
						_nextLook = DateTime.UtcNow + WaitAfter(outcome);
					}
				}

				_status = ShortStatus();
			} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
				throw;
			} catch (Exception e) {
				Log.Debug(new Said("couldn't check the Steam Replay: {0}", Log.Describe(e)), Bot.Name);
				_nextLook = DateTime.UtcNow + Rng.Minutes(60, 180);
			}

			if (!await Sleep(TimeSpan.FromMinutes(2), ct).ConfigureAwait(false)) {
				return;
			}
		}
	}

	/// <summary>How long until the next look: a day after a page was read (or the year was done), a few hours after a failure.</summary>
	private static TimeSpan WaitAfter(ReplayOutcome outcome) => outcome switch {
		ReplayOutcome.Claimed or ReplayOutcome.Done or ReplayOutcome.NotOut => TimeSpan.FromHours(20) + Rng.HumanMinutes(0, 480),
		_ => TimeSpan.FromHours(2) + Rng.HumanMinutes(0, 240)
	};

	/// <summary>The log line for a look, in the app's voice - never a token or an account id.</summary>
	private void Say(ReplayOutcome outcome) {
		int year = _engine.LookedYear;

		switch (outcome) {
			case ReplayOutcome.Claimed:
				Log.Reward(new Said("claimed the Steam Replay {0} badge", year), Bot.Name, topic: Topic.FreeStuff);

				break;
			case ReplayOutcome.NotOut:
				Log.Debug(new Said("Steam Replay {0} isn't out yet - it looks again tomorrow", year), Bot.Name);

				break;
			case ReplayOutcome.SignIn:
				Log.Debug(new Said("Steam Replay {0}: the page was the sign-in page - the web session isn't signed in; it tries again later", year), Bot.Name);

				break;
			case ReplayOutcome.Failed:
				Log.Debug(new Said("couldn't look at Steam Replay {0} - it tries again later", year), Bot.Name);

				break;
		}
	}

	/// <summary>A short line for the account card, or nothing when there is nothing to say.</summary>
	private Said ShortStatus() {
		int year = ReplayPages.YearFor(DateTime.UtcNow);

		if (_engine.DoneYear >= year) {
			return default;
		}

		return _engine.Last switch {
			ReplayOutcome.NotOut => new Said("Steam Replay {0}: not out yet", year),
			ReplayOutcome.SignIn => new Said("Steam Replay {0}: sign-in needed", year),
			ReplayOutcome.Failed => new Said("Steam Replay {0}: couldn't look", year),
			_ => default
		};
	}

	/// <summary>The 'events' command's lines for this account.</summary>
	public List<string> Report() {
		BotConfig c = Bot.Cfg;
		List<string> lines = [];

		// Sale events' own report already says Steam events are off for the account.
		if (!c.SaleEvents) {
			return lines;
		}

		if (!c.ClaimReplayBadge) {
			lines.Add(Indent + new Said("Steam Replay: off (Sale events → Claim the Steam Replay badge)"));

			return lines;
		}

		lines.Add(Indent + StateLine());

		return lines;
	}

	private Said StateLine() {
		int year = ReplayPages.YearFor(DateTime.UtcNow);

		if (_engine.DoneYear >= year) {
			return _engine.DoneAt is { } at
				? new Said("Steam Replay: {0} badge claimed ({1})", year, Fmt.Clock(at))
				: new Said("Steam Replay: {0} badge claimed", year);
		}

		if (_engine.LookedAt == DateTime.MinValue) {
			return new Said("Steam Replay: {0} not looked yet - it looks a few minutes after signing in", year);
		}

		string next = Fmt.Clock(_nextLook == DateTime.MinValue ? DateTime.UtcNow : _nextLook);

		return _engine.Last switch {
			ReplayOutcome.NotOut => new Said("Steam Replay: {0} not out yet - next look {1}", year, next),
			ReplayOutcome.SignIn => new Said("Steam Replay: {0} - Steam showed the sign-in page; next look {1}", year, next),
			ReplayOutcome.Failed => new Said("Steam Replay: {0} - couldn't look; next look {1}", year, next),
			ReplayOutcome.Waiting => WaitingLine(year),
			_ => new Said("Steam Replay: {0} - next look {1}", year, next)
		};
	}

	/// <summary>The waiting line, saying why when the account's day (or a break, or you on it) is what holds it.</summary>
	private Said WaitingLine(int year) {
		Said why = _gate?.Waiting() ?? default;

		return why.IsEmpty ? new Said("Steam Replay: {0} - waiting for the account", year) : new Said("Steam Replay: {0} - {1}", year, why);
	}

	/// <summary>Looks for the badge now, as 'freeitems' asks - the same page, without waiting for the day's look.</summary>
	public async Task<Said> TryNowAsync(CancellationToken ct) {
		ReplayOutcome outcome = await OneAtATimeAsync(() => _engine.TryNowAsync(DateTime.UtcNow, ct), ct).ConfigureAwait(false);
		int year = _engine.LookedYear;

		return outcome switch {
			ReplayOutcome.Claimed => new Said("Steam Replay {0}: badge claimed", year),
			ReplayOutcome.Done => new Said("Steam Replay {0}: already claimed", year),
			ReplayOutcome.NotOut => new Said("Steam Replay {0}: not out yet", year),
			ReplayOutcome.SignIn => new Said("Steam Replay {0}: Steam showed the sign-in page", year),
			_ => new Said("Steam Replay {0}: couldn't look", year)
		};
	}
}
