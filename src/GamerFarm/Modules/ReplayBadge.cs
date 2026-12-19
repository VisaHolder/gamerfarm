using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using GamerFarm.Config;
using GamerFarm.Core;

namespace GamerFarm.Modules;

/// <summary>
/// Reading Steam's Replay (year in review) answers. Pure - no network, no clock of its own - so the checks can feed it
/// saved pages and answers.
/// </summary>
/// <remarks>
/// The Replay page is a script app: a plain GET of it proves nothing, and its title is only what the shell says. The
/// year's data comes from <c>ISaleFeatureService/GetUserYearInReview</c>, the share image from
/// <c>GetUserYearInReviewShareImage</c>, and the badge itself shows on the account's badges page - which is the only
/// proof taken. Viewing the Replay is what awards the badge, so the module opens the page, asks for both, then looks.
/// </remarks>
public static class ReplayPages {
	/// <summary>The Replay page, as the site's own menu opens it.</summary>
	public const string PagePath = "/yearinreview/";

	/// <summary>The first Replay Steam made - no year before it can be a record's.</summary>
	public const int FirstYear = 2022;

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
	/// Whether GetUserYearInReview answered with that year's stats. No stats is the year not being out yet (Steam
	/// answers an empty response); stats for another year are an older Replay, not this one.
	/// </summary>
	public static bool ReviewData(string? json, int year) {
		if (Response(json) is not { } response) {
			return false;
		}

		if (!response.TryGetProperty("stats", out JsonElement stats) || (stats.ValueKind != JsonValueKind.Object)) {
			return false;
		}

		if (!stats.TryGetProperty("year", out JsonElement said) || (said.ValueKind != JsonValueKind.Number)) {
			return true;   // no year to check: the badge page is the proof
		}

		// A number too big for an int is a malformed year, not another year - read as no year.
		return !said.TryGetInt32(out int statsYear) || (statsYear == year);
	}

	/// <summary>Whether GetUserYearInReviewShareImage answered with an image - what the Replay page renders.</summary>
	public static bool ShareImage(string? json) {
		if (Response(json) is not { } response || !response.TryGetProperty("images", out JsonElement images) || (images.ValueKind != JsonValueKind.Array)) {
			return false;
		}

		return images.EnumerateArray().Any(static i => i.ValueKind == JsonValueKind.Object
			&& i.TryGetProperty("url_path", out JsonElement path) && (path.ValueKind == JsonValueKind.String) && !string.IsNullOrWhiteSpace(path.GetString()));
	}

	/// <summary>
	/// Whether the badges page shows the Steam Replay badge for that year - the only proof the badge was given. The
	/// page's badge row reads "Steam Replay {year}"; the year matters, since an older Replay's badge is not this one's.
	/// </summary>
	public static bool BadgeShown(string? html, int year) {
		if (string.IsNullOrEmpty(html) || IsLogin(html)) {
			return false;
		}

		// The badge's name is split over markup (a title, then the details), so the tags become spaces and the text is
		// read as one line: "Steam Replay 2026 View details".
		string text = WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", " ", RegexOptions.CultureInvariant));

		return Regex.IsMatch(text, $@"\bSteam\s+Replay\s+{year}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
	}

	/// <summary>The "response" object of a Steam Web API answer, or null when it isn't one.</summary>
	private static JsonElement? Response(string? json) {
		if (string.IsNullOrWhiteSpace(json)) {
			return null;
		}

		try {
			using JsonDocument doc = JsonDocument.Parse(json);

			return (doc.RootElement.ValueKind == JsonValueKind.Object) && doc.RootElement.TryGetProperty("response", out JsonElement response)
				&& (response.ValueKind == JsonValueKind.Object) ? response.Clone() : null;
		} catch (JsonException) {
			return null;
		}
	}

	/// <summary>The page's title, decoded, or empty.</summary>
	private static string Title(string html) {
		Match m = Regex.Match(html, "<title[^>]*>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : "";
	}
}

/// <summary>
/// What the Replay claim needs from Steam: the store page, the community badges page, and the Web API. The module's
/// comes from the account; the checks' is a fake.
/// </summary>
public interface IReplayWeb {
	/// <summary>
	/// A store page by its path, e.g. "/yearinreview/", with Steam's HTTP status (0 when no answer came at all). A null
	/// body means it didn't load - a 404 is no page, not a failure.
	/// </summary>
	Task<(string? Body, int Status)> ReadAsync(string path, CancellationToken ct);

	/// <summary>A community page by its path, e.g. "/profiles/&lt;id&gt;/badges/?l=english". Null when it didn't load.</summary>
	Task<string?> CommunityAsync(string path, CancellationToken ct);

	/// <summary>A Steam Web API GET, as the account's own session - the same shape as ISaleWeb's.</summary>
	Task<string?> ApiGetAsync(string service, string method, Dictionary<string, string>? args, CancellationToken ct);
}

/// <summary>The account's own web session.</summary>
internal sealed class BotReplayWeb(Bot bot) : IReplayWeb {
	public async Task<(string? Body, int Status)> ReadAsync(string path, CancellationToken ct) {
		(string? body, HttpStatusCode status) = await bot.Web.GetWithStatusAsync(new Uri(WebSession.Store, path), ct).ConfigureAwait(false);

		return (body, (int) status);
	}

	public Task<string?> CommunityAsync(string path, CancellationToken ct) => bot.Web.GetAsync(new Uri(WebSession.Community, path), ct);

	public Task<string?> ApiGetAsync(string service, string method, Dictionary<string, string>? args, CancellationToken ct) => bot.Web.ApiGetAsync(service, method, args, ct);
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
	/// <summary>The Replay was there and its badge now shows: the year is claimed.</summary>
	Claimed,
	/// <summary>Steam has no Replay for the year yet - not out, looked at again later.</summary>
	NotOut,
	/// <summary>The Replay answered but its badge doesn't show yet - looked at again later, never hammered.</summary>
	NotEarned,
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
/// The Steam Replay claim for one account: about one look a day at the latest Replay, the year kept once its badge
/// shows. Everything it decides goes through here; the module only adds the log lines.
/// </summary>
public sealed class ReplayEngine(IReplayWeb web, Func<BotConfig> cfg, Func<ulong> steamId, ReplayLedger ledger) {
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

	/// <summary>The year whose badge is claimed, or null.</summary>
	public int? DoneYear => ledger.Year;

	/// <summary>When that badge was claimed, or null.</summary>
	public DateTime? DoneAt => ledger.At;

	/// <summary>
	/// One look: off when the switches are, done when the year is already claimed, waiting when the account isn't ready,
	/// otherwise the Replay is opened and its badge looked for.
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

	/// <summary>
	/// The flow the Replay page itself runs: open the page, ask for the year's data and its share image, then read the
	/// badges page. Only a badge that shows there counts the year done.
	/// </summary>
	private async Task<ReplayOutcome> ClaimAsync(int year, DateTime nowUtc, CancellationToken ct) {
		ulong id = steamId();
		string idText = id.ToString(CultureInfo.InvariantCulture), yearText = year.ToString(CultureInfo.InvariantCulture);
		(string? page, int status) = (null, 0);

		try {
			(page, status) = await web.ReadAsync(ReplayPages.PagePath, ct).ConfigureAwait(false);
		} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
			throw;
		} catch (Exception) {
			// a failed read is handled below, like no page
		}

		if (page == null) {
			return Keep(year, nowUtc, status == 404 ? ReplayOutcome.NotOut : ReplayOutcome.Failed);
		}

		if (ReplayPages.IsLogin(page)) {
			return Keep(year, nowUtc, ReplayOutcome.SignIn);
		}

		// What the page's script asks for: this account's year in review. No stats: the Replay isn't out yet.
		string? review = await AskAsync("GetUserYearInReview", new Dictionary<string, string> { ["steamid"] = idText, ["year"] = yearText }, ct).ConfigureAwait(false);

		if (review == null) {
			return Keep(year, nowUtc, ReplayOutcome.Failed);
		}

		if (!ReplayPages.ReviewData(review, year)) {
			return Keep(year, nowUtc, ReplayOutcome.NotOut);
		}

		// The share image the page renders - asked the way the page asks it. A refusal alone doesn't end the look:
		// the badge page is the proof, and it's read either way.
		string? share = await AskAsync("GetUserYearInReviewShareImage", new Dictionary<string, string> {
			["steamid"] = idText,
			["year"] = yearText,
			["language"] = "english"
		}, ct).ConfigureAwait(false);
		bool shared = (share != null) && ReplayPages.ShareImage(share);

		// The badge itself, on the account's badges page - the only proof taken.
		string? badges = await CommunityAsync($"/profiles/{idText}/badges/?l=english", ct).ConfigureAwait(false);

		if (badges == null) {
			return Keep(year, nowUtc, ReplayOutcome.Failed);
		}

		if (ReplayPages.IsLogin(badges)) {
			return Keep(year, nowUtc, ReplayOutcome.SignIn);
		}

		if (ReplayPages.BadgeShown(badges, year)) {
			return Keep(year, nowUtc, ReplayOutcome.Claimed);
		}

		return Keep(year, nowUtc, shared ? ReplayOutcome.NotEarned : ReplayOutcome.Failed);
	}

	private async Task<string?> AskAsync(string method, Dictionary<string, string> args, CancellationToken ct) {
		try {
			return await web.ApiGetAsync("ISaleFeatureService", method, args, ct).ConfigureAwait(false);
		} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
			throw;
		} catch (Exception) {
			return null;
		}
	}

	private async Task<string?> CommunityAsync(string path, CancellationToken ct) {
		try {
			return await web.CommunityAsync(path, ct).ConfigureAwait(false);
		} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
			throw;
		} catch (Exception) {
			return null;
		}
	}

	/// <summary>Keeps what the look came to (the year too, when the badge showed) and sets the next one.</summary>
	private ReplayOutcome Keep(int year, DateTime nowUtc, ReplayOutcome outcome) {
		DateTime next = nowUtc + WaitAfter(outcome);

		NextLook = next;

		if (outcome == ReplayOutcome.Claimed) {
			if (!ledger.Mark(year, nowUtc, next)) {
				outcome = ReplayOutcome.Failed;
				NextLook = nowUtc + WaitAfter(outcome);
			}
		} else {
			ledger.NoteLook(nowUtc, next);
		}

		return outcome;
	}

	/// <summary>How long until the next look: a day after a page was read, a few hours after a failure.</summary>
	private static TimeSpan WaitAfter(ReplayOutcome outcome) => outcome switch {
		ReplayOutcome.Claimed or ReplayOutcome.Done or ReplayOutcome.NotOut or ReplayOutcome.NotEarned => TimeSpan.FromHours(20) + Rng.HumanMinutes(0, 480),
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
			ReplayOutcome.NotEarned => new Said("Steam Replay: {0} not earned yet - next look {1}", year, next),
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
			ReplayOutcome.NotEarned => new Said("Steam Replay {0}: badge not earned yet", year),
			ReplayOutcome.SignIn => new Said("Steam Replay {0}: sign-in needed", year),
			ReplayOutcome.Failed => new Said("Steam Replay {0}: couldn't look", year),
			_ => default
		};
	}
}

/// <summary>
/// The Steam Replay badge for one account: once the year's Replay is out, opens it - which is what Steam gives the badge
/// for - about once a day, keeps the year in state/replay-&lt;account&gt;.json once the badge shows, so it never happens
/// twice.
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
		_engine = new ReplayEngine(new BotReplayWeb(bot), () => bot.Cfg, () => bot.SteamId, _ledger);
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
			case ReplayOutcome.NotOut:
				Log.Debug(new Said("Steam Replay {0} isn't out yet - it looks again later", year), Bot.Name);

				break;
			case ReplayOutcome.NotEarned:
				Log.Debug(new Said("Steam Replay {0} was opened, but its badge doesn't show yet - it looks again later", year), Bot.Name);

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
			ReplayOutcome.NotEarned => new Said("Steam Replay {0}: badge not earned yet", year),
			ReplayOutcome.SignIn => new Said("Steam Replay {0}: Steam showed the sign-in page", year),
			_ => new Said("Steam Replay {0}: couldn't look", year)
		};
	}
}
