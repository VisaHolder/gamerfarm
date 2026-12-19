using System.Text.Json;
using GamerFarm.Config;
using GamerFarm.Modules;

/// <summary>
/// 2.2.2: the Steam Awards votes on the 2026 page. Its nominations were read as votes, so a category skipped in November was
/// voted again at every look, day and night, and the nominated ones were never voted. Fakes only.
/// </summary>
static class SaleVoteChecks {
	private static readonly DateTime Now = new(2026, 12, 19, 6, 0, 0, DateTimeKind.Utc);

	/// <summary>The 2026 voting page: three categories, nominated in two (150, 151), and the votes query as given (null: left out).</summary>
	private static string Page(object? votes, int account = 1) {
		static object Category(int id, params int[] apps) => new { voteid = id, start_time = 1797530400, end_time = 1798912800, app_discounts = apps.Select(static a => new { appid = a }) };
		List<object> queries = [
			new { queryKey = new object[] { "StoreSales.GetVoteDefinitions", 5350740 }, state = new { data = new { votes = new[] { Category(150, 292030, 1086940), Category(151, 2483190, 3321460), Category(152, 450540, 2307350, 2482940) } } } },
			new { queryKey = new object[] { "SteamAwards.GetUserNominations", 1 }, state = new { data = new[] { new { category_id = 150, appid = 292030 }, new { category_id = 151, appid = 2483190 }, new { category_id = 152, appid = 2215130 } } } }
		];

		if (votes != null) {
			queries.Add(new { queryKey = new object[] { "StoreSales.GetUserVotes", account, 5350740 }, state = new { data = votes } });
		}

		return "<script id=\"valve-ssr-data\">" + JsonSerializer.Serialize(new { renderContext = new { queryData = JsonSerializer.Serialize(new { queries }) } }) + "</script>";
	}

	private sealed class Web(string page, string? apiVotes) : ISaleWeb {
		public List<int> Voted { get; } = [];
		public int AskedVotes { get; private set; }

		public Task<string?> PageAsync(string path, CancellationToken ct) => Task.FromResult<string?>(path == "/steamawards" ? page : null);

		public Task<string?> ApiGetAsync(string service, string method, Dictionary<string, string>? args, CancellationToken ct) {
			if ((service != "IStoreSalesService") || (method != "GetUserVotes") || (args?["sale_appid"] != "5350740")) {
				return Task.FromResult<string?>(null);
			}

			AskedVotes++;

			return Task.FromResult(apiVotes);
		}

		public Task<string?> ApiPostAsync(string service, string method, Dictionary<string, string> form, CancellationToken ct) {
			Voted.Add(int.Parse(form["voteid"]));

			return Task.FromResult<string?>(JsonSerializer.Serialize(new { response = new { user_votes = new[] { new { voteid = int.Parse(form["voteid"]), appid = uint.Parse(form["appid"]) } } } }));
		}
	}

	/// <summary>So many looks an hour apart, every step each one wants.</summary>
	private static async Task<Web> Looks(string page, int looks, string? apiVotes = null) {
		Web web = new(page, apiVotes);
		SaleEventsEngine engine = new(web, static () => new BotConfig { SaleAwardsNominate = false, SaleAwardsVote = true, SaleNextFest = false }, static _ => 0, new Random(1));

		for (int i = 0; i < looks; i++) {
			await engine.LookAsync(Now.AddHours(i), CancellationToken.None);

			for (int step = 0; (step < 20) && engine.AnythingLeft; step++) {
				await engine.StepAsync(CancellationToken.None);
			}
		}

		return web;
	}

	public static async Task RunAsync(Action<string, bool, string> check) {
		SaleEventPages.Awards? read = SaleEventPages.ParseAwards(Page(new[] { new { voteid = 152, appid = 450540 } }));
		check("awards votes: the 2026 page's own votes are read, never its nominations", read is { VotesKnown: true, Votes.Count: 1, Categories.Count: 3 } && (read.Votes[152] == 450540), $"{read?.Votes.Count}");

		Web fresh = await Looks(Page(Array.Empty<object>()), 24);
		check("awards votes: a day of looks votes once in each category, nominated in or skipped - even when the page never shows the votes", fresh.Voted.Order().SequenceEqual([150, 151, 152]), string.Join(',', fresh.Voted));

		Web done = await Looks(Page(new[] { new { voteid = 150, appid = 292030 }, new { voteid = 151, appid = 2483190 }, new { voteid = 152, appid = 450540 } }), 3);
		check("awards votes: everything voted already (after a restart too) - nothing is voted", done.Voted.Count == 0, string.Join(',', done.Voted));

		Web unsaid = await Looks(Page(null), 3);
		check("awards votes: the page doesn't say what was voted, nor does Steam when asked - nothing is voted", (unsaid.Voted.Count == 0) && (unsaid.AskedVotes == 3), $"{unsaid.Voted.Count} votes, asked {unsaid.AskedVotes}");

		Web signedOut = await Looks(Page(Array.Empty<object>(), account: 0), 3);
		check("awards votes: the page came back signed out - its empty list isn't taken for no votes, nothing is voted", signedOut.Voted.Count == 0, string.Join(',', signedOut.Voted));

		Web asked = await Looks(Page(null), 3, """{"response":{"user_votes":[{"voteid":150,"appid":292030},{"voteid":152,"appid":450540}]}}""");
		check("awards votes: the page doesn't say, Steam does when asked - only the one left is voted, once", asked.Voted.SequenceEqual([151]), string.Join(',', asked.Voted));
	}
}
