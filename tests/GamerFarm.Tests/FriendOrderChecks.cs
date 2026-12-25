using System.Text.Json;
using GamerFarm.Config;
using GamerFarm.Core;
using GamerFarm.Modules;

/// <summary>
/// 2.3.1: copying a friend's achievement order and timing. Fake profiles only - nothing is asked of Steam.
/// </summary>
static class FriendOrderChecks {
	private static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
	private static readonly long Start = new DateTimeOffset(2026, 3, 1, 18, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

	private static Achievement Ach(string name, double? pct, int bit, bool unlocked = false, bool isProtected = false) => new() {
		Name = name, Display = name, StatId = 1, Bit = bit, Unlocked = unlocked, Protected = isProtected, GlobalPercent = pct
	};

	/// <summary>Ten achievements, most common first by name: A (90%) ... J (9%).</summary>
	private static List<Achievement> Game() => [.. Enumerable.Range(0, 10).Select(i => Ach($"ACH_{(char) ('A' + i)}", 90 - (i * 9), i))];

	/// <summary>The Web API's answer for a profile, each (name, unlock time or null for locked).</summary>
	private static string Api(params (string Name, long? At)[] list) => JsonSerializer.Serialize(new {
		playerstats = new {
			steamID = "76561190000000001", gameName = "Fake", success = true,
			achievements = list.Select(static a => new { apiname = a.Name, achieved = a.At == null ? 0 : 1, unlocktime = a.At ?? 0 })
		}
	});

	/// <summary>The community page's answer for a profile.</summary>
	private static string Xml(params (string Name, long? At)[] list) =>
		"<?xml version=\"1.0\" encoding=\"UTF-8\"?><playerstats><privacyState>public</privacyState><achievements>"
		+ string.Concat(list.Select(static a => $"<achievement closed=\"{(a.At == null ? 0 : 1)}\"><name><![CDATA[{a.Name}]]></name><apiname><![CDATA[{a.Name.ToLowerInvariant()}]]></apiname>"
			+ (a.At is { } at ? $"<unlockTimestamp>{at}</unlockTimestamp>" : "") + "</achievement>"))
		+ "</achievements></playerstats>";

	/// <summary>A good friend: all ten over nine days, in their own order (J, the rarest, third), with a cluster after the first.</summary>
	private static (string, long?)[] Good() {
		string[] order = ["ACH_B", "ACH_A", "ACH_J", "ACH_C", "ACH_E", "ACH_D", "ACH_F", "ACH_H", "ACH_G", "ACH_I"];
		long[] gaps = [0, 3 * 60, 2 * 3600, 26 * 3600, 3 * 3600, 90 * 60, 48 * 3600, 5 * 3600, 70 * 3600, 2 * 3600];
		long t = Start;

		return [.. order.Select((n, i) => { t += gaps[i]; return (n, (long?) t); })];
	}

	public static Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		HashSet<string> wanted = FriendOrder.Wanted(Game());
		FriendOrder.Read good = FriendOrder.ParseApi(Api(Good()));

		// ── reading a profile ──
		Check("friend order: the Web API's answer is read - ten unlocked of ten, finished", good.Kind == FriendOrder.Kind.Ok && good.Finished && good.Unlocked.Count == 10, $"{good.Kind} {good.Unlocked.Count}/{good.Listed}");
		FriendOrder.Read page = FriendOrder.ParseXml(Xml(Good()));
		Check("friend order: the community page says the same, names in lower case", page.Finished && page.Unlocked.Keys.Order().SequenceEqual(good.Unlocked.Keys.Order()) && page.Unlocked["ach_j"] == good.Unlocked["ach_j"]);
		Check("friend order: a private profile reads as private (API and page)",
			FriendOrder.ParseApi("{\"playerstats\":{\"error\":\"Profile is not public\",\"success\":false}}").Kind == FriendOrder.Kind.Private
			&& FriendOrder.ParseXml("<?xml version=\"1.0\"?><response><error><![CDATA[This profile is private.]]></error></response>").Kind == FriendOrder.Kind.Private
			&& FriendOrder.ParseXml("<playerstats><privacyState>private</privacyState></playerstats>").Kind == FriendOrder.Kind.Private);
		Check("friend order: a game the friend doesn't have, and Steam's error pages, aren't templates",
			FriendOrder.ParseApi("{\"playerstats\":{\"error\":\"Requested app has no stats\",\"success\":false}}").Kind == FriendOrder.Kind.NotOwned
			&& FriendOrder.ParseXml("<!DOCTYPE html><html><body>profile</body></html>").Kind == FriendOrder.Kind.Error
			&& FriendOrder.ParseApi(null).Kind == FriendOrder.Kind.Error && FriendOrder.ParseApi("<html>502</html>").Kind == FriendOrder.Kind.Error
			&& FriendOrder.ParseXml("").Kind == FriendOrder.Kind.Error);

		// ── the checks ──
		Check("friend order: a good template passes", FriendOrder.Check(good, wanted, Now) == FriendOrder.Verdict.Good);

		long minute = Start + 7;
		FriendOrder.Read oneMinute = FriendOrder.ParseApi(Api([.. Game().Select((a, i) => (a.Name, (long?) (minute + i)))]));
		Check("friend order: every unlock in the same minute is rejected (an unlock tool)", FriendOrder.Check(oneMinute, wanted, Now) == FriendOrder.Verdict.OneMinute);

		FriendOrder.Read mostlyOneMinute = FriendOrder.ParseApi(Api([.. Game().Select((a, i) => (a.Name, (long?) (i < 6 ? minute + i : minute + (i * 86400))))]));
		Check("friend order: six of ten in one minute is rejected too, even spread over days", FriendOrder.Check(mostlyOneMinute, wanted, Now) == FriendOrder.Verdict.OneMinute);

		FriendOrder.Read quick = FriendOrder.ParseApi(Api([.. Game().Select((a, i) => (a.Name, (long?) (Start + (i * 3600))))]));
		Check("friend order: all ten in nine hours (not over more than a day) is rejected", FriendOrder.Check(quick, wanted, Now) == FriendOrder.Verdict.TooQuick);

		FriendOrder.Read low = FriendOrder.ParseApi(Api([.. Good().Take(7).Select(static a => (a.Item1, a.Item2)), ("ACH_OTHER1", Start + 900000), ("ACH_OTHER2", Start + 990000)]));
		Check("friend order: one with 7 of our 10 (70%) is rejected for low coverage", FriendOrder.Check(low, wanted, Now) == FriendOrder.Verdict.LowCoverage, FriendOrder.Coverage(low.Unlocked.Keys, wanted).ToString("0.00"));

		FriendOrder.Read eight = FriendOrder.ParseApi(Api([.. Good().Take(8).Select(static a => (a.Item1, a.Item2))]));
		Check("friend order: 8 of our 10 (80%) is enough", FriendOrder.Check(eight, wanted, Now) == FriendOrder.Verdict.Good);

		FriendOrder.Read unfinished = FriendOrder.ParseApi(Api([.. Good().Take(9).Select(static a => (a.Item1, a.Item2)), ("ACH_I", null)]));
		Check("friend order: a friend who didn't finish (9 of 10) isn't taken", FriendOrder.Check(unfinished, wanted, Now) == FriendOrder.Verdict.NotFinished);

		(string, long?)[] early = Good();
		early[4] = (early[4].Item1, new DateTimeOffset(2006, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds());
		(string, long?)[] zero = Good();
		zero[2] = (zero[2].Item1, 0);
		(string, long?)[] future = Good();
		future[9] = (future[9].Item1, new DateTimeOffset(Now.AddDays(30)).ToUnixTimeSeconds());
		Check("friend order: an unlock from before Steam had achievements, a 0 time or one in the future is rejected",
			FriendOrder.Check(FriendOrder.ParseApi(Api(early)), wanted, Now) == FriendOrder.Verdict.BadTimes
			&& FriendOrder.Check(FriendOrder.ParseApi(Api(zero)), wanted, Now) == FriendOrder.Verdict.BadTimes
			&& FriendOrder.Check(FriendOrder.ParseApi(Api(future)), wanted, Now) == FriendOrder.Verdict.BadTimes);
		DateTime jAdded = DateTimeOffset.FromUnixTimeSeconds(Start + 86400 * 30).UtcDateTime;
		Check("friend order: an unlock from before the achievement existed is rejected",
			FriendOrder.Check(good, wanted, Now, n => n == "ach_j" ? jAdded : DateTime.MinValue) == FriendOrder.Verdict.BadTimes
			&& FriendOrder.Check(good, wanted, Now, _ => DateTime.MinValue) == FriendOrder.Verdict.Good);

		// ── finding one among friends ──
		static Task Pause(CancellationToken _) => Task.CompletedTask;
		static Task<(string?, int)> Answer(string? body, int status) => Task.FromResult((body, status));
		string html = "<!DOCTYPE html><html><body>profile</body></html>";

		// What Steam really sends: a private profile is a 403 with no body; a game the friend doesn't have, a 400.
		Check("friend order: a 403 is a private profile, a 400 or 404 a game the friend doesn't have",
			FriendOrder.Classify(null, 403, false).Kind == FriendOrder.Kind.Private && FriendOrder.Classify(null, 403, true).Kind == FriendOrder.Kind.Private
			&& FriendOrder.Classify(null, 400, false).Kind == FriendOrder.Kind.NotOwned && FriendOrder.Classify(null, 404, true).Kind == FriendOrder.Kind.NotOwned);
		Check("friend order: no answer, a 429 and a 5xx are for now only; a 401 or a page that can't be read isn't",
			new[] { 0, 429, 500, 502, 503 }.All(static st => FriendOrder.Classify(null, st, false).Kind == FriendOrder.Kind.Error)
			&& FriendOrder.Classify(null, 401, false).Kind == FriendOrder.Kind.Unusable
			&& FriendOrder.Classify("{not json", 200, false).Kind == FriendOrder.Kind.Unusable);
		Check("friend order: a community page that is HTML (the profile, sent for a game they don't have) is NotOwned",
			FriendOrder.Classify(html, 200, true).Kind == FriendOrder.Kind.NotOwned && FriendOrder.Classify(Xml(Good()), 200, true).Finished
			&& FriendOrder.Classify(Api(Good()), 200, false).Finished);

		Dictionary<ulong, (string?, int)> apiAnswers = new() {
			[1] = (null, 403),         // private
			[2] = (null, 401),         // the API won't take the token for this: the page is asked
			[3] = (Api(Good()), 200)
		};
		Dictionary<ulong, (string?, int)> pageAnswers = new() { [2] = (Xml([.. Game().Select((a, i) => (a.Name, (long?) (minute + i)))]), 200) };
		int apiAsked = 0, pageAsked = 0;
		Task<(string?, int)> ApiFetch(ulong id, CancellationToken _) { apiAsked++; return Task.FromResult(apiAnswers.GetValueOrDefault(id, (null, 0))); }
		Task<(string?, int)> PageFetch(ulong id, CancellationToken _) { pageAsked++; return Task.FromResult(pageAnswers.GetValueOrDefault(id, (null, 0))); }

		FriendOrder.Found found = FriendOrder.FindAsync([1, 2, 3, 4], ApiFetch, PageFetch, wanted, Now, Pause, CancellationToken.None).GetAwaiter().GetResult();
		Check("friend order: past a private friend (403, page not asked) and an unlock-tool friend, the third is taken - the fourth isn't asked",
			found.Template != null && found.From == 3 && found.Asked == 3 && apiAsked == 3 && pageAsked == 1, $"{found.From} {found.Asked} {apiAsked}/{pageAsked} {found.Why}");
		Check("friend order: the template is in the friend's time order", found.Template?.Names.SequenceEqual(Good().Select(static g => g.Item1.ToLowerInvariant())) == true);

		FriendOrder.Found none = FriendOrder.FindAsync([], ApiFetch, PageFetch, wanted, Now, Pause, CancellationToken.None).GetAwaiter().GetResult();
		Check("friend order: no friends - none, nothing asked", none.Template == null && none.Asked == 0 && !none.OnlyErrors);

		FriendOrder.Found onlyPrivate = FriendOrder.FindAsync([1], ApiFetch, PageFetch, wanted, Now, Pause, CancellationToken.None).GetAwaiter().GetResult();
		Check("friend order: only a private friend (403) - none (rarity order), looked for again in two weeks", onlyPrivate.Template == null && !onlyPrivate.OnlyErrors
			&& !FriendOrder.LookDue(Now, onlyPrivate.OnlyErrors, Now.AddDays(13)) && FriendOrder.LookDue(Now, onlyPrivate.OnlyErrors, Now.AddDays(14)));

		// Eight friends, none with the game: one request each (the 400 is the answer - no page), and two weeks before the next look.
		int notOwnedApi = 0, notOwnedPage = 0;
		FriendOrder.Found nobodyHasIt = FriendOrder.FindAsync([.. Enumerable.Range(20, 8).Select(static i => (ulong) i)],
			(_, _) => { notOwnedApi++; return Answer(null, 400); }, (_, _) => { notOwnedPage++; return Answer(html, 200); },
			wanted, Now, Pause, CancellationToken.None).GetAwaiter().GetResult();
		Check("friend order: 8 friends without the game (400) - 8 requests, not 16, and asked again in two weeks, not a day",
			nobodyHasIt.Template == null && !nobodyHasIt.OnlyErrors && notOwnedApi == 8 && notOwnedPage == 0, $"{notOwnedApi}/{notOwnedPage} {nobodyHasIt.OnlyErrors}");

		FriendOrder.Found htmlPage = FriendOrder.FindAsync([30, 31], static (_, _) => Answer(null, 401), (_, _) => Answer(html, 200),
			wanted, Now, Pause, CancellationToken.None).GetAwaiter().GetResult();
		Check("friend order: the API turned away and the page HTML - the game isn't theirs, two weeks", htmlPage.Template == null && !htmlPage.OnlyErrors
			&& htmlPage.Why == "doesn't have it, doesn't have it", htmlPage.Why);

		Task<(string?, int)> Throws(ulong id, CancellationToken _) => throw new HttpRequestException("Steam is down");
		FriendOrder.Found errors = FriendOrder.FindAsync([5, 6, 7], Throws, static (_, _) => Answer(null, 0), wanted, Now, Pause, CancellationToken.None).GetAwaiter().GetResult();
		Check("friend order: Steam timing out for everyone - none, and looked for again in a day", errors.Template == null && errors.OnlyErrors && errors.Asked == 3
			&& FriendOrder.LookDue(Now, true, Now.AddDays(1)) && !FriendOrder.LookDue(Now, true, Now.AddHours(20)));
		FriendOrder.Found down = FriendOrder.FindAsync([5, 6], static (_, _) => Answer(null, 503), static (_, _) => Answer(null, 502), wanted, Now, Pause, CancellationToken.None).GetAwaiter().GetResult();
		FriendOrder.Found mixed = FriendOrder.FindAsync([5, 6], static (id, _) => Answer(null, id == 5 ? 503 : 403), static (_, _) => Answer(null, 502), wanted, Now, Pause, CancellationToken.None).GetAwaiter().GetResult();
		Check("friend order: 5xx for everyone is for a day; one clear answer among them makes it two weeks", down.OnlyErrors && !mixed.OnlyErrors);

		int many = 0;
		FriendOrder.FindAsync([.. Enumerable.Range(10, 40).Select(static i => (ulong) i)], (_, _) => { many++; return Answer(null, 0); },
			static (_, _) => Answer(null, 0), wanted, Now, Pause, CancellationToken.None).GetAwaiter().GetResult();
		Check($"friend order: at most {FriendOrder.MaxFriends} friends are asked about a game", many == FriendOrder.MaxFriends, many.ToString());

		// ── the order ──
		FriendTemplate tpl = FriendOrder.Build(good);
		List<Achievement> game = Game();
		Achievement extra = Ach("ACH_NEW", 50, 20);   // not in the template: after D (63%), before F (45%) - the friend's E-D-F
		game.Add(extra);
		List<string> order = FriendOrder.Order(game, tpl);
		Check("friend order: the order is the friend's", order.Take(3).SequenceEqual(["ACH_B", "ACH_A", "ACH_J"]), string.Join(",", order));
		Check("friend order: one missing from the template goes into the rarity order around it - between D (63%) and F (45%)",
			order.IndexOf("ACH_NEW") == order.IndexOf("ACH_D") + 1 && order.IndexOf("ACH_NEW") + 1 == order.IndexOf("ACH_F"), string.Join(",", order));
		Check("friend order: one with no figure goes last", FriendOrder.Order([.. game, Ach("ACH_NOFIG", null, 21)], tpl)[^1] == "ACH_NOFIG");

		// J (9%) is third for the friend, but the rarity floor hasn't opened it: the pick is the next of the eligible ones.
		List<Achievement> eligible = [.. game.Where(static a => a.Name is not ("ACH_B" or "ACH_A" or "ACH_J"))];
		Check("friend order: the pick is the first ELIGIBLE one in the friend's order", FriendOrder.Pick(eligible, order, static _ => false).Name == "ACH_C");
		Check("friend order: an add-on-looking one still waits for the base game's", FriendOrder.Pick(eligible, order, static a => a.Name == "ACH_C").Name == "ACH_E");
		Check("friend order: one turned down last look steps aside", FriendOrder.Pick(eligible, order, static _ => false, "ACH_C").Name == "ACH_E");

		// ── the pacing ──
		FriendOrder.Step? afterB = FriendOrder.Pace(tpl, "ACH_B", 60, 150, new Random(1));
		Check("friend order: the friend's 3-minute follow-up is a cluster, at the game's shortest wait", afterB is { Cluster: true, Minutes: 60 }, afterB?.ToString() ?? "null");
		FriendOrder.Step? afterC = FriendOrder.Pace(tpl, "ACH_C", 60, 150, new Random(1));
		Check("friend order: the friend's 3-hour gap is a full wait", afterC is { Cluster: false } && afterC.Value.Minutes >= 60, afterC?.ToString() ?? "null");
		Check("friend order: the last of the template, and one not in it, give no pace (the usual waits)",
			FriendOrder.Pace(tpl, "ACH_I", 60, 150, new Random(1)) == null && FriendOrder.Pace(tpl, "ACH_NEW", 60, 150, new Random(1)) == null);

		Random rng = new(7);
		bool neverFaster = true;
		string worst = "";

		for (int run = 0; run < 400; run++) {
			// Any history at all, minutes to weeks apart, and any of the game's ranges, grind's included.
			long t = Start;
			List<string> names = [];
			List<long> times = [];

			for (int i = 0; i < 12; i++) {
				t += rng.Next(4) switch { 0 => rng.Next(0, 300), 1 => rng.Next(300, 7200), 2 => rng.Next(7200, 86400), _ => rng.Next(86400, 86400 * 14) };
				names.Add($"a{i}");
				times.Add(t);
			}

			FriendTemplate any = new(names, times);
			(int lo, int hi) = rng.Next(3) switch { 0 => (60, 150), 1 => (20, 120), _ => (12, 24) };

			foreach (string n in names) {
				if (FriendOrder.Pace(any, n, lo, hi, rng) is { } step && ((step.Minutes < lo) || (step.PlayedFactor < 1.0) || (step.PlayedFactor > 1.6) || (step.Minutes > hi * 3))) {
					neverFaster = false;
					worst = $"{step} for {lo}-{hi}";
				}
			}
		}

		Check("friend order: the scaled waits are never under the game's shortest, nor the play needed under its figure", neverFaster, worst);

		foreach (int pace in new[] { 0, 1, 2 }) {
			int shortest = AchievementPacer.PaceMinutes(pace, 60);
			bool ok = Enumerable.Range(0, 200).All(i => AchievementPacer.PaceMinutes(pace, FriendOrder.Pace(tpl, tpl.Names[i % (tpl.Count - 1)], 60, 150, new Random(i))!.Value.Minutes) >= shortest);
			Check($"friend order: at pace {pace} the copied wait is never shorter than that pace's own shortest", ok);
		}

		// ── a friend who got 30 in one two-hour sitting: their clusters only allow a burst, never more ──
		// Four minutes apart, then one more the next day - a full gap, so the template has a typical gap to scale by.
		FriendTemplate sitting = new([.. Enumerable.Range(0, 31).Select(static i => $"s{i}")],
			[.. Enumerable.Range(0, 30).Select(static i => Start + (i * 240L)), Start + 86400]);

		// The same 29 unlocks with a friend template (copy) and on the plain rarity path (null: no template, no step). The burst
		// draws come from one generator and the template's wait jitter from another, so both paths see the same burst rolls -
		// the only difference between them is the template.
		(int Quick, int LongestNoPlay) Sit(int chance, int seed, FriendTemplate? copy) {
			Random r = new(seed);
			Random jitter = new(seed + 1000);
			int left = 0, quickCount = 0, run = 0, longest = 0;

			for (int i = 0; i < 29; i++) {
				FriendOrder.Step? step = copy == null ? null : FriendOrder.Pace(copy, $"s{i}", 60, 150, jitter);
				(bool q, left) = AchievementPacer.NextBurst(true, step, left, chance, r);
				quickCount += q ? 1 : 0;
				// left > 0: the next one skips the played-time gate (see Due) - the thing that must stay short.
				run = left > 0 ? run + 1 : 0;
				longest = Math.Max(longest, run);
			}

			return (quickCount, longest);
		}

		Check("friend order: every gap of that sitting is a cluster in the template", Enumerable.Range(0, 29).All(i => FriendOrder.Pace(sitting, $"s{i}", 60, 150, new Random(i)) is { Cluster: true }));
		Check("friend order: 30 in one sitting at a 0% burst chance - no quick follow-ups at all (the chance is still rolled)", Sit(0, 1, sitting).Quick == 0);
		bool capped = Enumerable.Range(0, 50).All(seed => Sit(100, seed, sitting).LongestNoPlay <= 2);
		Check("friend order: 30 in one sitting even at 100% - never more than 2 in a row skip the play needed (3 to a cluster), then it counts again", capped);
		int[] usual = [.. Enumerable.Range(0, 50).Select(seed => Sit(12, seed, sitting).Quick)];
		int[] rarity = [.. Enumerable.Range(0, 50).Select(seed => Sit(12, seed, null).Quick)];
		Check("friend order: 30 in one sitting at the usual 12% - quick follow-ups stay a minority (not 29 of 29)", usual.Max() < 20 && usual.Average() < 10, $"max {usual.Max()}, mean {usual.Average():0.0}");
		Check("friend order: 30 in one sitting at 12%, over 50 seeds - never more quick follow-ups than the rarity path, on average, at the most, or for any seed",
			usual.Average() <= rarity.Average() && usual.Max() <= rarity.Max() && usual.Zip(rarity).All(static p => p.First <= p.Second),
			$"friend max {usual.Max()} mean {usual.Average():0.00}; rarity max {rarity.Max()} mean {rarity.Average():0.00}");

		// A friend with clusters and long gaps mixed (every third gap a day): fewer chances to burst, never more.
		FriendTemplate mixedSitting = new([.. Enumerable.Range(0, 31).Select(static i => $"s{i}")],
			[.. Enumerable.Range(0, 31).Select(static i => Start + (i / 3 * 86400L) + (i % 3 * 240L))]);
		int[] mixedQuick = [.. Enumerable.Range(0, 50).Select(seed => Sit(12, seed, mixedSitting).Quick)];
		int[] mixedQuick100 = [.. Enumerable.Range(0, 50).Select(seed => Sit(100, seed, mixedSitting).Quick)];
		int[] rarity100 = [.. Enumerable.Range(0, 50).Select(seed => Sit(100, seed, null).Quick)];
		Check("friend order: a friend with long gaps among the clusters gives no more quick follow-ups than the rarity path, at 12% and at 100%",
			mixedQuick.Zip(rarity).All(static p => p.First <= p.Second) && mixedQuick100.Zip(rarity100).All(static p => p.First <= p.Second)
			&& mixedQuick.Average() <= rarity.Average() && mixedQuick.Max() <= rarity.Max(),
			$"12%: friend max {mixedQuick.Max()} mean {mixedQuick.Average():0.00}; 100%: friend mean {mixedQuick100.Average():0.00}, rarity mean {rarity100.Average():0.00}");
		Check("friend order: a long gap in the friend's history never bursts, whatever the chance",
			!AchievementPacer.NextBurst(true, new FriendOrder.Step(90, 1.2, false), 0, 100, new Random(1)).Quick
			&& !AchievementPacer.NextBurst(true, new FriendOrder.Step(90, 1.2, false), 2, 100, new Random(1)).Quick);
		Check("friend order: nothing that may burst next - no burst, friend or not", !AchievementPacer.NextBurst(false, new FriendOrder.Step(60, 1, true), 2, 100, new Random(1)).Quick
			&& !AchievementPacer.NextBurst(false, null, 2, 100, new Random(1)).Quick);

		// ── the setting ──
		Check("friend order: the setting is on by default", new BotConfig().AchievementCopyFriend);
		Check("friend order: the setting is in the settings list", Settings.Bot.Any(static d => d.Name == nameof(BotConfig.AchievementCopyFriend)));

		return Task.CompletedTask;
	}
}
