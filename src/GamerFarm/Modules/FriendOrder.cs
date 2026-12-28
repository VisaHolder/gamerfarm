using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using GamerFarm.Core;

namespace GamerFarm.Modules;

/// <summary>
/// 2.3.1: one real player's unlock history in a game - the order they earned its achievements in, and when. Kept in time
/// order; the names are the API names, lower case (the community page and the Web API don't agree on case).
/// </summary>
public sealed record FriendTemplate(List<string> Names, List<long> Times) {
	private Dictionary<string, int>? _at;

	/// <summary>Where each achievement comes in the template, by lower-case API name.</summary>
	public IReadOnlyDictionary<string, int> At {
		get {
			if (_at == null) {
				Dictionary<string, int> at = new(StringComparer.Ordinal);

				for (int i = 0; i < Names.Count; i++) {
					at.TryAdd(Names[i], i);
				}

				_at = at;
			}

			return _at;
		}
	}

	public int Count => Names.Count;
}

/// <summary>
/// 2.3.1: copying a real player's achievement order and timing (AchievementCopyFriend).
///
/// The rarity order is what most players do, which is not what any one player does. So, for a game being worked on, the
/// account's own Steam friends are asked - a few, gently, once in a while - for one who finished it (100%) with a public
/// profile, and their unlock order and the gaps between their unlocks become the template. Every rule of the pacer still
/// holds: the template only decides which of the achievements that may go now goes first, and how long the wait after it
/// is - never shorter than the human pacing limits.
///
/// A template has to pass three checks (<see cref="Check"/>): it covers at least 80% of what this account would unlock,
/// its unlocks are spread over more than a day and not mostly in one minute (that is somebody else's unlock tool), and
/// no unlock time is impossible: 0, in the future, or from before Steam had achievements at all (October 2007). Steam
/// doesn't say when each achievement was added, and the app keeps no release dates, so that is the only floor the
/// pacer has; <c>existedSince</c> is there for a real per-achievement date, should one ever be known.
/// </summary>
internal static class FriendOrder {
	/// <summary>The most friends asked about one game in one look.</summary>
	internal const int MaxFriends = 8;

	/// <summary>The most friends a human-mode account asks about one game: a person clicks through a few profiles, not eight.</summary>
	internal const int MaxFriendsHuman = 4;

	/// <summary>The share of what this account would unlock that a template has to cover.</summary>
	internal const double MinCoverage = 0.8;

	/// <summary>Unlocks closer than this in the template were one moment of play - a cluster.</summary>
	internal const long ClusterSeconds = 10 * 60;

	/// <summary>
	/// No achievement on Steam is older than this: achievements came to Steam with The Orange Box, October 2007. An unlock
	/// time before it (or 0, which Steam gives for "unknown") can't be real.
	/// </summary>
	internal static readonly DateTime AchievementsBegan = new(2007, 10, 10, 0, 0, 0, DateTimeKind.Utc);

	/// <summary>
	/// What one profile said about one game. <see cref="Error"/> is Steam not answering properly for now (no answer, a
	/// timeout, a 5xx, a 429) - asked again in a day; <see cref="Unusable"/> is an answer that can't be used and won't get
	/// better by asking tomorrow (an unexpected 4xx, a page that can't be read) - asked again in two weeks like the rest.
	/// </summary>
	internal enum Kind { Ok, Private, NotOwned, Error, Unusable }

	/// <summary>
	/// One read of a profile's achievements in a game: what kind of answer it was, the unlocked ones (lower-case API name
	/// to unlock time, Unix seconds), and how many the page listed in all.
	/// </summary>
	internal sealed record Read(Kind Kind, Dictionary<string, long> Unlocked, int Listed) {
		public static Read Of(Kind kind) => new(kind, new Dictionary<string, long>(StringComparer.Ordinal), 0);

		/// <summary>Every achievement listed is unlocked: the player finished the game.</summary>
		public bool Finished => (Kind == Kind.Ok) && (Listed > 0) && (Unlocked.Count == Listed);
	}

	/// <summary>Why a template was or wasn't taken.</summary>
	internal enum Verdict { Good, NotFinished, LowCoverage, OneMinute, TooQuick, BadTimes }

	/// <summary>
	/// The Web API's answer (ISteamUserStats/GetPlayerAchievements): playerstats.achievements, each with apiname, achieved
	/// and unlocktime. A private profile says so in playerstats.error; a game the player doesn't have says it has no stats.
	/// </summary>
	internal static Read ParseApi(string? json) {
		if (string.IsNullOrWhiteSpace(json)) {
			return Read.Of(Kind.Error);
		}

		try {
			using JsonDocument doc = JsonDocument.Parse(json);

			if (!doc.RootElement.TryGetProperty("playerstats", out JsonElement stats) || (stats.ValueKind != JsonValueKind.Object)) {
				return Read.Of(Kind.Error);
			}

			if (stats.TryGetProperty("error", out JsonElement error)) {
				string text = (error.GetString() ?? "").ToLowerInvariant();

				return Read.Of(text.Contains("not public", StringComparison.Ordinal) || text.Contains("private", StringComparison.Ordinal) ? Kind.Private
					: text.Contains("no stats", StringComparison.Ordinal) || text.Contains("not own", StringComparison.Ordinal) ? Kind.NotOwned
					: Kind.Error);
			}

			if (!stats.TryGetProperty("achievements", out JsonElement list) || (list.ValueKind != JsonValueKind.Array)) {
				// success with no list: a game without achievements, or one the player has none of the stats for
				return stats.TryGetProperty("success", out JsonElement ok) && (ok.ValueKind == JsonValueKind.True) ? Read.Of(Kind.NotOwned) : Read.Of(Kind.Error);
			}

			Dictionary<string, long> unlocked = new(StringComparer.Ordinal);
			int listed = 0;

			foreach (JsonElement a in list.EnumerateArray()) {
				if (!a.TryGetProperty("apiname", out JsonElement name) || (name.GetString() is not { Length: > 0 } api)) {
					continue;
				}

				listed++;

				if (a.TryGetProperty("achieved", out JsonElement got) && (got.ValueKind == JsonValueKind.Number) && (got.GetInt32() == 1)) {
					long at = a.TryGetProperty("unlocktime", out JsonElement t) && (t.ValueKind == JsonValueKind.Number) ? t.GetInt64() : 0;
					unlocked[api.ToLowerInvariant()] = at;
				}
			}

			return new Read(Kind.Ok, unlocked, listed);
		} catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) {
			return Read.Of(Kind.Error);
		}
	}

	/// <summary>
	/// The community page's answer (/profiles/&lt;id&gt;/stats/&lt;app&gt;/achievements/?xml=1): playerstats/achievements, each
	/// achievement closed="1" when unlocked, with apiname and unlockTimestamp. A private profile answers with an error, or a
	/// privacyState of private; a game the player doesn't have sends the profile's own page instead, which isn't XML.
	/// </summary>
	internal static Read ParseXml(string? xml) {
		if (string.IsNullOrWhiteSpace(xml)) {
			return Read.Of(Kind.Error);
		}

		try {
			XElement root = XDocument.Parse(xml).Root ?? throw new FormatException("empty");
			string Text(XElement? e) => (e?.Value ?? "").Trim();

			if (root.Element("error") is { } error) {
				return Read.Of(Text(error).Contains("private", StringComparison.OrdinalIgnoreCase) ? Kind.Private : Kind.NotOwned);
			}

			if (root.Name.LocalName != "playerstats") {
				return Read.Of(Kind.Error);
			}

			string privacy = Text(root.Element("privacyState"));

			if (privacy.Equals("private", StringComparison.OrdinalIgnoreCase)
				|| (privacy.Equals("friendsonly", StringComparison.OrdinalIgnoreCase) && (root.Element("achievements") == null))) {
				return Read.Of(Kind.Private);
			}

			if (root.Element("achievements") is not { } list) {
				return Read.Of(Kind.NotOwned);
			}

			Dictionary<string, long> unlocked = new(StringComparer.Ordinal);
			int listed = 0;

			foreach (XElement a in list.Elements("achievement")) {
				string api = Text(a.Element("apiname"));

				if (api.Length == 0) {
					continue;
				}

				listed++;

				if ((string?) a.Attribute("closed") == "1") {
					unlocked[api.ToLowerInvariant()] = long.TryParse(Text(a.Element("unlockTimestamp")), NumberStyles.Integer, CultureInfo.InvariantCulture, out long at) ? at : 0;
				}
			}

			return new Read(Kind.Ok, unlocked, listed);
		} catch (Exception e) when (e is System.Xml.XmlException or FormatException or InvalidOperationException) {
			return Read.Of(Kind.Error);
		}
	}

	/// <summary>
	/// The achievements this account would unlock in the game, for the coverage check: everything it can reach that a client
	/// may set, unlocked or not - not the ones Steam's servers award, not Valve's mass-granted GLOBAL_ ones.
	/// </summary>
	internal static HashSet<string> Wanted(IEnumerable<Achievement> reach) =>
		new(reach.Where(static a => a.Settable && !a.Name.StartsWith("GLOBAL_", StringComparison.Ordinal)).Select(static a => a.Name.ToLowerInvariant()), StringComparer.Ordinal);

	/// <summary>The share of <paramref name="wanted"/> the template has (1 when nothing is wanted).</summary>
	internal static double Coverage(IReadOnlyCollection<string> names, IReadOnlyCollection<string> wanted) {
		if (wanted.Count == 0) {
			return 1;
		}

		HashSet<string> has = names as HashSet<string> ?? new HashSet<string>(names, StringComparer.Ordinal);

		return wanted.Count(has.Contains) / (double) wanted.Count;
	}

	/// <summary>Does a template kept from before still cover what this account would unlock now (the game may have grown)?</summary>
	internal static bool Covers(FriendTemplate t, IReadOnlyCollection<string> wanted) => Coverage([.. t.At.Keys], wanted) >= MinCoverage;

	/// <summary>
	/// Is this profile's history usable as a template? The player finished the game; it covers at least 80% of what this
	/// account would unlock; the unlocks are spread over more than a day, and no one minute holds more than half of them
	/// (an unlock tool sets them all at once - that's another cheater, not a player); and every unlock time is a real one:
	/// not 0, not in the future, never before achievements came to Steam, and not before <paramref name="existedSince"/> says
	/// the achievement existed, when given (the pacer has no such date - Steam doesn't publish one).
	/// </summary>
	internal static Verdict Check(Read read, IReadOnlyCollection<string> wanted, DateTime now, Func<string, DateTime>? existedSince = null) {
		if (!read.Finished) {
			return Verdict.NotFinished;
		}

		if (Coverage(read.Unlocked.Keys, wanted) < MinCoverage) {
			return Verdict.LowCoverage;
		}

		long began = ToUnix(AchievementsBegan);
		long latest = ToUnix(now.AddDays(1));

		foreach ((string name, long at) in read.Unlocked) {
			long since = existedSince == null ? began : Math.Max(began, ToUnix(existedSince(name)));

			if ((at <= 0) || (at < since) || (at > latest)) {
				return Verdict.BadTimes;
			}
		}

		long first = read.Unlocked.Values.Min();
		long last = read.Unlocked.Values.Max();

		if (read.Unlocked.Count > 1) {
			int inOneMinute = read.Unlocked.Values.GroupBy(static t => t / 60).Max(static g => g.Count());

			if (inOneMinute * 2 > read.Unlocked.Count) {
				return Verdict.OneMinute;
			}
		}

		return last - first > 24 * 60 * 60 ? Verdict.Good : Verdict.TooQuick;
	}

	/// <summary>
	/// One answer, with the HTTP status Steam gave (0: none came). Steam says a private profile with a 403 and a game the
	/// player doesn't have with a 400 (404 too), and no body comes back for either - so the status decides those, not the
	/// body. No answer, a 429 and a 5xx are for now only. A community page that isn't XML at all is the profile's own page,
	/// which Steam sends for a game the player doesn't have.
	/// </summary>
	internal static Read Classify(string? body, int status, bool page) {
		if (status == 403) {
			return Read.Of(Kind.Private);
		}

		if (status is 400 or 404) {
			return Read.Of(Kind.NotOwned);
		}

		if ((status == 0) || (status == 429) || (status >= 500)) {
			return Read.Of(Kind.Error);
		}

		if (status is >= 300 and < 500) {
			return Read.Of(Kind.Unusable);
		}

		if (string.IsNullOrWhiteSpace(body)) {
			return Read.Of(Kind.Error);
		}

		Read read = page ? ParseXml(body) : ParseApi(body);

		if (read.Kind != Kind.Error) {
			return read;
		}

		string start = body.TrimStart();

		return page && (start.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) || start.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
			? Read.Of(Kind.NotOwned)
			: Read.Of(Kind.Unusable);
	}

	/// <summary>The template out of a profile that passed: its unlocks in time order (ties by name, so it reads the same every time).</summary>
	internal static FriendTemplate Build(Read read) {
		List<KeyValuePair<string, long>> inOrder = [.. read.Unlocked.OrderBy(static kv => kv.Value).ThenBy(static kv => kv.Key, StringComparer.Ordinal)];

		return new FriendTemplate([.. inOrder.Select(static kv => kv.Key)], [.. inOrder.Select(static kv => kv.Value)]);
	}

	/// <summary>What a look for a template found: the template and whose it is (0 and null: none), and why not.</summary>
	/// <param name="OnlyErrors">Steam didn't answer properly for anyone (no answer, a timeout, a 5xx) - looked for again sooner.</param>
	internal sealed record Found(FriendTemplate? Template, ulong From, int Asked, bool OnlyErrors, string Why);

	internal static readonly Found NoFriends = new(null, 0, 0, false, "no friends to ask");

	/// <summary>
	/// Asks up to <see cref="MaxFriends"/> of <paramref name="friends"/>, one at a time with <paramref name="pause"/> in
	/// between, for a usable template: the Web API first (<paramref name="api"/>), and the community page
	/// (<paramref name="page"/>) only when the API gave no clear answer. Each fetch gives the body and the HTTP status
	/// (see <see cref="Classify"/>). The first friend whose history passes <see cref="Check"/> is taken. A fetch that throws
	/// counts as no answer; only a cancel stops it. <paramref name="most"/> asks fewer (a human-mode account).
	/// </summary>
	internal static async Task<Found> FindAsync(IReadOnlyList<ulong> friends, Func<ulong, CancellationToken, Task<(string? Body, int Status)>> api,
		Func<ulong, CancellationToken, Task<(string? Body, int Status)>> page, IReadOnlyCollection<string> wanted, DateTime now,
		Func<CancellationToken, Task> pause, CancellationToken ct, Func<string, DateTime>? existedSince = null, int most = MaxFriends) {
		if (friends.Count == 0) {
			return NoFriends;
		}

		int asked = 0;
		bool anyAnswer = false;
		List<string> why = [];

		async Task<Read> Ask(Func<ulong, CancellationToken, Task<(string? Body, int Status)>> fetch, bool isPage, ulong id) {
			try {
				(string? body, int status) = await fetch(id, ct).ConfigureAwait(false);

				return Classify(body, status, isPage);
			} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
				throw;
			} catch (Exception) {
				return Read.Of(Kind.Error);
			}
		}

		foreach (ulong id in friends.Take(Math.Clamp(most, 1, MaxFriends))) {
			if (asked > 0) {
				await pause(ct).ConfigureAwait(false);
			}

			asked++;
			Read read = await Ask(api, false, id).ConfigureAwait(false);

			// No clear answer from the API (none, or one it can't use - a token it won't take for this, say): the page.
			if (read.Kind is Kind.Error or Kind.Unusable) {
				await pause(ct).ConfigureAwait(false);
				read = await Ask(page, true, id).ConfigureAwait(false);
			}

			if (read.Kind == Kind.Error) {
				why.Add("no answer");

				continue;
			}

			anyAnswer = true;

			if (read.Kind == Kind.Unusable) {
				why.Add("unreadable");

				continue;
			}

			if (read.Kind != Kind.Ok) {
				why.Add(read.Kind == Kind.Private ? "private" : "doesn't have it");

				continue;
			}

			Verdict verdict = Check(read, wanted, now, existedSince);

			if (verdict == Verdict.Good) {
				return new Found(Build(read), id, asked, false, "");
			}

			why.Add(verdict.ToString());
		}

		return new Found(null, 0, asked, !anyAnswer, string.Join(", ", why));
	}

	/// <summary>
	/// The order to earn in: the template's, with the achievements missing from it put into the rarity order around them -
	/// each one where it is most in step with its neighbours: the place with the fewest rarer ones before it and more common
	/// ones after it (the first such place on a tie). One with no figure goes last.
	/// </summary>
	internal static List<string> Order(IEnumerable<Achievement> candidates, FriendTemplate t) {
		List<Achievement> all = [.. candidates];
		List<Achievement> order = [.. all.Where(a => t.At.ContainsKey(a.Name.ToLowerInvariant())).OrderBy(a => t.At[a.Name.ToLowerInvariant()])];

		foreach (Achievement missing in all.Where(a => !t.At.ContainsKey(a.Name.ToLowerInvariant())).OrderByDescending(static a => a.GlobalPercent ?? -1)) {
			double p = missing.GlobalPercent ?? -1;

			if (p < 0) {
				order.Add(missing);

				continue;
			}

			// Out of step at the very front: every more common one comes after it. Each step back past one changes that by one.
			int cost = order.Count(x => (x.GlobalPercent ?? -1) > p);
			int best = cost, at = 0;

			for (int i = 0; i < order.Count; i++) {
				double x = order[i].GlobalPercent ?? -1;
				cost += x < p ? 1 : x > p ? -1 : 0;

				if (cost < best) {
					(best, at) = (cost, i + 1);
				}
			}

			order.Insert(at, missing);
		}

		return [.. order.Select(static a => a.Name)];
	}

	/// <summary>
	/// Which of the eligible ones goes next in that order: the first of them in it. Base game first still - an add-on-looking
	/// one (<paramref name="later"/>) waits for every base-game one, as in the rarity order - and one turned down on the last
	/// look (<paramref name="skip"/>) steps aside when there is another.
	/// </summary>
	internal static Achievement Pick(IReadOnlyList<Achievement> eligible, IReadOnlyList<string> order, Func<Achievement, bool> later, string? skip = null) {
		List<Achievement> sure = [.. eligible.Where(a => !later(a))];
		List<Achievement> pool = sure.Count > 0 ? sure : [.. eligible];

		if ((skip != null) && (pool.Count > 1)) {
			pool.RemoveAll(a => a.Name == skip);
		}

		Dictionary<string, int> at = new(StringComparer.Ordinal);

		for (int i = 0; i < order.Count; i++) {
			at.TryAdd(order[i], i);
		}

		return pool.OrderBy(a => at.GetValueOrDefault(a.Name, int.MaxValue)).ThenByDescending(static a => a.GlobalPercent ?? -1).First();
	}

	/// <summary>Whether the one after <paramref name="pick"/> in that order may come in a quick burst (see AchievementPacer.MayBurst).</summary>
	internal static bool NextMayBurst(IReadOnlyList<Achievement> eligible, Achievement pick, IReadOnlyList<string> order, Func<Achievement, bool> later, int minPct) {
		List<Achievement> rest = [.. eligible.Where(a => a.Name != pick.Name)];

		return (minPct < 100) && (rest.Count > 0) && AchievementPacer.MayBurst(Pick(rest, order, later), minPct);
	}

	/// <summary>The wait after one unlock, from the template.</summary>
	/// <param name="Minutes">The clock wait before the pace, never under the game's own shortest (<c>lo</c>).</param>
	/// <param name="PlayedFactor">The share of the play needed, 1 to 1.6 - never under the game's own figure.</param>
	/// <param name="Cluster">The player got the next one within minutes: a quick follow-up, where the burst rules allow one.</param>
	internal readonly record struct Step(int Minutes, double PlayedFactor, bool Cluster);

	/// <summary>
	/// The template's gap after <paramref name="pick"/>, scaled to this game's own pacing: the template's typical gap (the
	/// middle of its gaps longer than a cluster) is the middle of this game's range (<paramref name="lo"/>-<paramref name="hi"/>
	/// minutes, before the pace), and the gap after this one is that times how much longer or shorter the player's was - a
	/// tenth either way at random, so two accounts copying the same friend don't match. Never under <paramref name="lo"/>,
	/// never over three times <paramref name="hi"/> (a player's week away is days not played, which the hours already pace).
	/// Null when the template can't say: the pick isn't in it, it's the template's last, or it has no gaps longer than a
	/// cluster.
	/// </summary>
	internal static Step? Pace(FriendTemplate t, string pick, int lo, int hi, Random rng) {
		lo = Math.Max(1, lo);
		hi = Math.Max(lo, hi);

		if (!t.At.TryGetValue(pick.ToLowerInvariant(), out int i) || (i >= t.Count - 1)) {
			return null;
		}

		List<long> full = [];

		for (int k = 0; k + 1 < t.Count; k++) {
			long d = t.Times[k + 1] - t.Times[k];

			if (d >= ClusterSeconds) {
				full.Add(d);
			}
		}

		if (full.Count == 0) {
			return null;
		}

		full.Sort();
		double typical = full[full.Count / 2];
		long gap = Math.Max(0, t.Times[i + 1] - t.Times[i]);
		double ratio = Math.Clamp(gap / typical, 0, 3);
		double mid = (lo + hi) / 2.0;
		int minutes = (int) Math.Round(mid * ratio * (0.9 + (rng.NextDouble() * 0.2)));

		return new Step(Math.Clamp(minutes, lo, hi * 3), Math.Clamp(ratio, 1.0, 1.6), gap < ClusterSeconds);
	}

	/// <summary>How long before a game is looked at again for a template: a day after Steam gave no answers, otherwise two weeks.</summary>
	internal static bool LookDue(DateTime lastLook, bool soon, DateTime now) =>
		(lastLook == DateTime.MinValue) || (now - lastLook >= (soon ? TimeSpan.FromDays(1) : TimeSpan.FromDays(14)));

	private static long ToUnix(DateTime when) => new DateTimeOffset(DateTime.SpecifyKind(when, DateTimeKind.Utc)).ToUnixTimeSeconds();
}
