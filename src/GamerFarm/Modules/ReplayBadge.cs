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
/// <c>/replay/my/{year}</c> on the store - asked for in English, like the other Steam pages the app reads - and a session
/// that isn't signed in is sent to the sign-in page instead. Steam puts the Replay out in December; before December the
/// latest one is the previous year's.
/// </remarks>
public static class ReplayPages {
	/// <summary>The first Replay Steam made - no year before it can be a record's.</summary>
	public const int FirstYear = 2022;

	/// <summary>The path of a year's Replay page, in English (Steam's title is localized otherwise).</summary>
	public static string PathFor(int year) => $"/replay/my/{year}?l=english";

	/// <summary>
	/// The latest Replay: this year's from December on, last year's before that. Only the latest is ever looked at - an
	/// older year is not what the badge is about.
	/// </summary>
	public static int YearFor(DateTime nowUtc) => nowUtc.Month >= 12 ? nowUtc.Year : nowUtc.Year - 1;

	/// <summary>
	/// Whether the page is Steam's sign-in page: a session problem, not a missing Replay. A Replay page signed out has
	/// sign-in links in its header too, so only the page itself counts - its route, its sign-in form, its title.
	/// </summary>
	public static bool IsLogin(string? html) {
		if (string.IsNullOrEmpty(html)) {
			return false;
		}

		return Title(html).Equals("Sign In", StringComparison.OrdinalIgnoreCase)
			|| html.Contains("\"route\":\"/login\"", StringComparison.Ordinal)
			|| html.Contains("id=\"login_form\"", StringComparison.OrdinalIgnoreCase)
			|| html.Contains("action=\"https://login.steampowered.com", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Whether the page is that year's Replay - the page that gives the badge. Three things together: the English title,
	/// with the year at its end ("&lt;name&gt;'s STEAM REPLAY {year}"), a Replay payload or route marker, and not one of
	/// Steam's "no Replay for this year" pages. Any one alone could be an error page that happens to name the year.
	/// </summary>
	public static bool HasReplay(string? html, int year) {
		if (string.IsNullOrEmpty(html) || IsLogin(html) || NotAvailable(html)) {
			return false;
		}

		return Regex.IsMatch(Title(html), $@"STEAM\s+REPLAY\s+{year}\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
			&& (ReplayUrl(html, year) || ReplayRoute(html));
	}

	/// <summary>The page's title as it came, decoded - for the debug line that says what a mismatched page was.</summary>
	public static string TitleOf(string? html) => string.IsNullOrEmpty(html) ? "" : Title(html!);

	/// <summary>
	/// Steam's "no Replay for this year" state: the words in its title marker, the error element it renders, or - English
	/// being pinned - its sentence in the body. The words are looked for in the marker after the display name, so an
	/// account called "Error" isn't taken for an error page.
	/// </summary>
	private static bool NotAvailable(string html) {
		Match marker = Regex.Match(Title(html), @"STEAM\s+REPLAY\b.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		return (marker.Success && Regex.IsMatch(marker.Value, @"\b(?:not\s+available|unavailable|no\s+replay|sorry|error)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
			|| Regex.IsMatch(html, @"(?i)steam\s+replay[^<>]{0,80}(?:not\s+available|isn'?t\s+available|unavailable)", RegexOptions.CultureInvariant)
			|| Regex.IsMatch(html, "(?i)(?:id|class)=\"[^\"]*replay[_-]?(?:error|unavailable|notfound)[^\"]*\"", RegexOptions.CultureInvariant);
	}

	/// <summary>
	/// A link to a Replay page of that year in the page's own metadata (og:url, canonical) - the payload marker, and
	/// language-independent. The hub link every store page has ("/replay") carries no year.
	/// </summary>
	private static bool ReplayUrl(string html, int year) =>
		Regex.Matches(html, @"https?://[^""'<>\s]+/replay/[^""'<>\s]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
			.Any(m => Regex.IsMatch(m.Value, $@"\b{year}\b", RegexOptions.CultureInvariant));

	/// <summary>The React route of a Replay page, where the page carries one.</summary>
	private static bool ReplayRoute(string html) => html.Contains("\"route\":\"/replay", StringComparison.OrdinalIgnoreCase);

	/// <summary>The page's title, decoded, or empty.</summary>
	private static string Title(string html) {
		Match m = Regex.Match(html, "<title[^>]*>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : "";
	}
}

/// <summary>What the Replay claim needs from Steam - one store page and its status. The module's comes from the account; the checks' is a fake.</summary>
public interface IReplayWeb {
	/// <summary>
	/// A store page by its path, e.g. "/replay/my/2026?l=english", with Steam's HTTP status (0 when no answer came at
	/// all). A null body means it didn't load - a 404 is no page, not a failure.
	/// </summary>
	Task<(string? Body, int Status)> ReadAsync(string path, CancellationToken ct);
}

/// <summary>The account's own web session.</summary>
internal sealed class BotReplayWeb(Bot bot) : IReplayWeb {
	public async Task<(string? Body, int Status)> ReadAsync(string path, CancellationToken ct) {
		(string? body, HttpStatusCode status) = await bot.Web.GetWithStatusAsync(new Uri(WebSession.Store, path), ct).ConfigureAwait(false);

		return (body, (int) status);
	}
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
/// The year whose Replay badge was claimed - and when it last looked and when it looks next - kept in
/// state/replay-&lt;account&gt;.json: one claim a year, and a restart doesn't ask the page again, however often gamer.farm
/// restarts. A newer year than the one kept is tried (a new Replay is out); the same or an older one waits.
/// </summary>
public sealed class ReplayLedger(string path) {
	private sealed class Saved {
		public int? Year { get; set; }
		public DateTime? At { get; set; }
		public DateTime? LastLook { get; set; }
		public DateTime? NextLook { get; set; }
	}

	/// <summary>The year already claimed, or null when none was (or the file couldn't be read).</summary>
	public int? Year { get; private set; }

	/// <summary>When it was claimed, for the report.</summary>
	public DateTime? At { get; private set; }

	/// <summary>The last look at the page, claimed or not - so a restart keeps the day's pacing.</summary>
	public DateTime? LastLook { get; private set; }

	/// <summary>When to look next, kept with the last look.</summary>
	public DateTime? NextLook { get; private set; }

	public static ReplayLedger Load(string path) {
		ReplayLedger ledger = new(path);

		try {
			if (!File.Exists(path) || JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is not { } saved) {
				return ledger;
			}

			// A record from a bad clock (or a hand-edited file) mustn't park the claim for decades: only a plausible year counts.
			if (saved.Year is { } year && (year >= ReplayPages.FirstYear) && (year <= DateTime.UtcNow.Year + 1)) {
				ledger.Year = saved.Year;
				ledger.At = saved.At;
			}

			ledger.LastLook = saved.LastLook;
			ledger.NextLook = saved.NextLook;
		} catch (Exception) {
			// An unreadable record is no record: the page is looked at again, which costs one visit.
		}

		return ledger;
	}

	/// <summary>Keeps the year as claimed, with the look that claimed it and the next one. False when it couldn't be saved.</summary>
	public bool Mark(int year, DateTime atUtc, DateTime nextLook) {
		try {
			Write(new Saved { Year = year, At = atUtc, LastLook = atUtc, NextLook = nextLook });
			Year = year;
			At = atUtc;
			LastLook = atUtc;
			NextLook = nextLook;

			return true;
		} catch (Exception) {
			return false;
		}
	}

	/// <summary>Keeps the pacing after a look that claimed nothing. Best effort: a failed save only means a restart looks sooner.</summary>
	public void NoteLook(DateTime atUtc, DateTime nextLook) {
		LastLook = atUtc;
		NextLook = nextLook;

		try {
			Write(new Saved { Year = Year, At = At, LastLook = atUtc, NextLook = nextLook });
		} catch (Exception) {
			// in memory for this run; a restart will look again, which is what it did before this was kept
		}
	}

	private void Write(Saved saved) {
		if (Path.GetDirectoryName(path) is { Length: > 0 } dir) {
			Directory.CreateDirectory(dir);
		}

		AtomicFile.Write(path, JsonSerializer.Serialize(saved));
	}
}

/// <summary>
/// The Steam Replay claim for one account: about one look a day at the latest Replay's page, the year kept once claimed.
/// Everything it decides goes through here; the module only adds the log lines.
/// </summary>
public sealed class ReplayEngine(IReplayWeb web, Func<BotConfig> cfg, ReplayLedger ledger) {
	/// <summary>The year the last look was about.</summary>
	public int LookedYear { get; private set; }

	/// <summary>When it last ran in this process - a look that waited counts too.</summary>
	public DateTime LookedAt { get; private set; } = DateTime.MinValue;

	/// <summary>When it last ran, kept across restarts (from the state file).</summary>
	public DateTime? LastLook => LookedAt != DateTime.MinValue ? LookedAt : ledger.LastLook;

	/// <summary>When it looks next - kept across restarts too.</summary>
	public DateTime NextLook { get; private set; } = ClampNext(ledger.NextLook);

	/// <summary>What the last look came to.</summary>
	public ReplayOutcome Last { get; private set; }

	/// <summary>The title of the last page read, or null - what a page that wasn't the Replay is said by.</summary>
	public string? LastTitle { get; private set; }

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
			NextLook = nowUtc + WaitAfter(ReplayOutcome.Done);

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
		int status = 0;

		try {
			(page, status) = await web.ReadAsync(ReplayPages.PathFor(year), ct).ConfigureAwait(false);
		} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
			throw;
		} catch (Exception) {
			page = null;
		}

		LastTitle = page == null ? null : ReplayPages.TitleOf(page);

		ReplayOutcome outcome = page == null
			? status == 404 ? ReplayOutcome.NotOut : ReplayOutcome.Failed   // no page: a 404 is "not out", anything else a failure
			: ReplayPages.IsLogin(page) ? ReplayOutcome.SignIn
			: !ReplayPages.HasReplay(page, year) ? ReplayOutcome.NotOut
			: ReplayOutcome.Claimed;

		DateTime next = nowUtc + WaitAfter(outcome);

		if (outcome == ReplayOutcome.Claimed) {
			if (!ledger.Mark(year, nowUtc, next)) {
				outcome = ReplayOutcome.Failed;
				next = nowUtc + WaitAfter(outcome);
			}
		} else {
			ledger.NoteLook(nowUtc, next);
		}

		NextLook = next;

		return outcome;
	}

	/// <summary>How long until the next look: a day after a page was read, a few hours after a failure.</summary>
	private static TimeSpan WaitAfter(ReplayOutcome outcome) => outcome switch {
		ReplayOutcome.Claimed or ReplayOutcome.Done or ReplayOutcome.NotOut => TimeSpan.FromHours(20) + Rng.HumanMinutes(0, 480),
		_ => TimeSpan.FromHours(2) + Rng.HumanMinutes(0, 240)
	};

	/// <summary>
	/// A next look more than two days ahead is a bad clock or a hand-edited file - taken as it is, it would park the
	/// claim for years. One in the past is simply due.
	/// </summary>
	private static DateTime ClampNext(DateTime? next) =>
		next is { } n && (n <= DateTime.UtcNow + TimeSpan.FromDays(2)) ? n : DateTime.MinValue;
}

/// <summary>
/// The 'events' line and the account card's short line for the Replay claim, from plain values - so the checks can try
/// every state without a bot.
/// </summary>
public static class ReplayReport {
	/// <summary>The line under 'events' for one account.</summary>
	public static Said Events(int year, int? doneYear, DateTime? doneAt, DateTime? lastLook, DateTime nextLook, ReplayOutcome last) {
		if (doneYear >= year) {
			return doneAt is { } at
				? new Said("Steam Replay: {0} badge claimed ({1})", year, Fmt.Clock(at))
				: new Said("Steam Replay: {0} badge claimed", year);
		}

		if (lastLook == null) {
			return new Said("Steam Replay: {0} not looked yet - it looks a few minutes after signing in", year);
		}

		string next = Fmt.Clock(nextLook == DateTime.MinValue ? lastLook.Value : nextLook);

		return last switch {
			ReplayOutcome.NotOut => new Said("Steam Replay: {0} not out yet - next look {1}", year, next),
			ReplayOutcome.SignIn => new Said("Steam Replay: {0} - Steam showed the sign-in page; next look {1}", year, next),
			ReplayOutcome.Failed => new Said("Steam Replay: {0} - couldn't look; next look {1}", year, next),
			ReplayOutcome.Waiting => new Said("Steam Replay: {0} - waiting for the account", year),
			_ => new Said("Steam Replay: {0} - next look {1}", year, next)
		};
	}

	/// <summary>The account card's short line, or nothing when there is nothing to say.</summary>
	public static Said Status(int year, int? doneYear, ReplayOutcome last) {
		if (doneYear >= year) {
			return default;
		}

		return last switch {
			ReplayOutcome.NotOut => new Said("Steam Replay {0}: not out yet", year),
			ReplayOutcome.SignIn => new Said("Steam Replay {0}: sign-in needed", year),
			ReplayOutcome.Failed => new Said("Steam Replay {0}: couldn't look", year),
			_ => default
		};
	}
}

/// <summary>
/// The Steam Replay badge for one account: once the year's Replay is out, views its page - which is what Steam gives the
/// badge for - about once a day, and keeps the year in state/replay-&lt;account&gt;.json so it never happens twice.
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

	/// <summary>
	/// What 'events' and the card read: one immutable copy of the engine's state, swapped whole after each look, so a
	/// report never sees half of one look and half of another - and never touches the human gate.
	/// </summary>
	private readonly Lock _lookGate = new();
	private Look _look;

	private sealed record Look(int? DoneYear, DateTime? DoneAt, DateTime? LastLook, DateTime NextLook, ReplayOutcome Last);

	private HumanGate? _gate;

	public ReplayBadge(Bot bot) : base(bot) {
		_ledger = ReplayLedger.Load(Path.Combine(ConfigStore.ConfigDir, "state", $"replay-{bot.Name}.json"));
		_engine = new ReplayEngine(new BotReplayWeb(bot), () => bot.Cfg, _ledger);
		_look = Snapshot();
	}

	public override string Name => "steam replay";

	public override string Status {
		get {
			if (!Bot.Cfg.SaleEvents || !Bot.Cfg.ClaimReplayBadge) {
				return "";
			}

			Look look = Now();

			return ReplayReport.Status(ReplayPages.YearFor(DateTime.UtcNow), look.DoneYear, look.Last);
		}
	}

	private Look Snapshot() => new(_engine.DoneYear, _engine.DoneAt, _engine.LastLook, _engine.NextLook, _engine.Last);

	private Look Now() {
		lock (_lookGate) {
			return _look;
		}
	}

	/// <summary>The four checks around a look, as the loop sees them.</summary>
	private ReplayConditions Conditions() => new(Bot.IsOnline, Bot.Web.Ready, Bot.Paused, _gate?.Open ?? false);

	private async Task<T> OneAtATimeAsync<T>(Func<Task<T>> work, CancellationToken ct) {
		await _busy.WaitAsync(ct).ConfigureAwait(false);

		try {
			T result = await work().ConfigureAwait(false);

			// Taken while the turn is still held: the report's copy is one look's state, never half of this one and half
			// of a look the command started meanwhile.
			Look look = Snapshot();

			lock (_lookGate) {
				_look = look;
			}

			return result;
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

				if (DateTime.UtcNow >= _engine.NextLook) {
					ReplayOutcome outcome = await OneAtATimeAsync(() => _engine.LookAsync(DateTime.UtcNow, Conditions(), ct), ct).ConfigureAwait(false);

					Say(outcome);

					// A claim shows on the account, so a human-mode account spaces what comes next after it.
					if ((outcome == ReplayOutcome.Claimed) && Bot.Cfg.LegitMode) {
						_gate.Space(10, 60);
					}
				}
			} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
				throw;
			} catch (Exception e) {
				Log.Debug(new Said("couldn't check the Steam Replay: {0}", Log.Describe(e)), Bot.Name);
			}

			if (!await Sleep(TimeSpan.FromMinutes(2), ct).ConfigureAwait(false)) {
				return;
			}
		}
	}

	/// <summary>The log line for a look, in the app's voice - never a token or an account id.</summary>
	private void Say(ReplayOutcome outcome) {
		int year = _engine.LookedYear;

		switch (outcome) {
			case ReplayOutcome.Claimed:
				Log.Reward(new Said("claimed the Steam Replay {0} badge", year), Bot.Name, topic: Topic.FreeStuff);

				break;
			case ReplayOutcome.NotOut when _engine.LastTitle is { Length: > 0 } title:
				// Once an hour at most, and only when the page changes: a page that isn't the Replay says what it was, for
				// working out why (a changed title, an error state), without a line every look.
				Log.DebugOnChange($"replay:{Bot.Name}", new Said("Steam Replay {0}: the page had no Replay (title \"{1}\") - it looks again later",
					year, Log.Scrub(title.Length > 120 ? title[..120] : title)), Bot.Name);

				break;
			case ReplayOutcome.NotOut:
				Log.Debug(new Said("Steam Replay {0} isn't out yet - it looks again later", year), Bot.Name);

				break;
			case ReplayOutcome.SignIn:
				Log.Debug(new Said("Steam Replay {0}: the page was the sign-in page - the web session isn't signed in; it tries again later", year), Bot.Name);

				break;
			case ReplayOutcome.Failed:
				Log.Debug(new Said("couldn't look at Steam Replay {0} - it tries again later", year), Bot.Name);

				break;
		}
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

		Look look = Now();

		lines.Add(Indent + ReplayReport.Events(ReplayPages.YearFor(DateTime.UtcNow), look.DoneYear, look.DoneAt, look.LastLook, look.NextLook, look.Last));

		return lines;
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
