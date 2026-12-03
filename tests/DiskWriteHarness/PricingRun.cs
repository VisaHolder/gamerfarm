using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace DiskWriteHarness;

/// <summary>
/// 2.1.0: an hour of market pricing against a pretend market, and what it writes to disk, file by file.
/// </summary>
/// <remarks>
/// <para>
/// The config folder starts the size the home server's is (2026-12-02): a price book of 28,000 prices (~2.5 MB), a set finder
/// of 1,750 games (~1.3 MB), 900 market quotes, 60 games of spare-item prices and 3,500 game names. Then 360 market lookups,
/// one every 10 seconds as the market's hourly limit allows: per quarter hour, a set finder batch (40 requests, every page
/// also learned into the price book, as in the app), 30 inventory searches of 100 prices each, 12 single-item quotes in the
/// wallet's own currency and 8 spare-item game searches, and a game name learned every 10th lookup. Then the way out
/// (<c>BotManager.Flush</c>).
/// </para>
/// <para>
/// The clock: everything here runs in seconds, so the saves that wait for time to pass are told it has - the price book's
/// 30 seconds, the names' 5 minutes and (2.1.0) the minute's saves are each let go when their time would have come.
/// </para>
/// <para>
/// Counted from the files themselves, the same way for any version: a file whose time or size changed after a step was
/// written - whole (its size counted), or for a journal by what was added to it. Runs against 2.0.9 as it does against 2.1.0.
/// </para>
/// </remarks>
public static class PricingRun {
	public sealed class FileTally {
		public int Writes;
		public long Bytes;
	}

	private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
	private static readonly Assembly App = typeof(GamerFarm.Core.SetFinder).Assembly;

	/// <summary>The run, in <paramref name="root"/> (made and filled here). File name (under config/) → its writes in the
	/// hour, and on the way out after it.</summary>
	public static async Task<(Dictionary<string, FileTally> Hour, Dictionary<string, FileTally> WayOut)> RunAsync(string root, int lookups = 360) {
		string config = Path.Combine(root, "config"), state = Path.Combine(config, "state");
		Directory.CreateDirectory(state);
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig();
		Random rng = new(42);
		DateTime now = DateTime.UtcNow;

		// ── the folder as the home server has it ──
		Dictionary<string, object> prices = new(StringComparer.Ordinal) { ["~searches-in-dollars"] = new { Usd = 1, At = 0 } };
		long old = new DateTimeOffset(now.AddHours(-30)).ToUnixTimeSeconds();

		for (int g = 0; g < 2800; g++) {
			for (int c = 0; c < 10; c++) {
				prices[$"753/1/{100000 + g}-Card {c}"] = new { Usd = Math.Round(0.03m + (rng.Next(0, 300) / 100m), 2), At = old };
			}
		}

		File.WriteAllText(Path.Combine(state, "prices.json"), JsonSerializer.Serialize(prices));

		Dictionary<string, object> games = [];

		for (int g = 0; g < 1750; g++) {
			uint app = (uint) (200000 + g);
			games[app.ToString(CultureInfo.InvariantCulture)] = new {
				Name = $"Set Game {app}", Size = 10, SizeAt = now.AddDays(-3).Ticks, FilledAt = now.AddDays(-2).Ticks,
				Cards = Enumerable.Range(1, 10).ToDictionary(c => $"{app}-Card {c}", c => new { Usd = 3 + rng.Next(0, 20), Listings = rng.Next(10, 200), At = now.AddDays(-2).Ticks }),
				Outside = false
			};
		}

		File.WriteAllText(Path.Combine(state, "setfinder.json"), JsonSerializer.Serialize(new {
			Day = (now.Year * 10000) + (now.Month * 100) + now.Day, Walked = 0, Frontier = 0, MarketTotal = 101192, FillsToday = 0,
			LastLook = now.AddMinutes(-20).Ticks, AskedAt = now.Ticks, Games = games,
			Hints = Enumerable.Range(0, 300).ToDictionary(i => (300000 + i).ToString(CultureInfo.InvariantCulture), i => new { UsdCents = 0, At = 0L, Rank = i + 1, RankAt = now.Ticks }),
			SeedsAt = now.Ticks
		}));

		File.WriteAllText(Path.Combine(state, "marketquotes.json"), JsonSerializer.Serialize(Enumerable.Range(0, 900).Select(i => new {
			Hash = $"{100000 + i}-Card 1", Currency = 20, Lowest = 10 + (i % 50), Median = 11 + (i % 50), Sales = 100 + i, At = now.AddDays(-2).Ticks
		})));

		File.WriteAllText(Path.Combine(state, "spareprices.json"), JsonSerializer.Serialize(Enumerable.Range(0, 60).Select(i => new {
			App = 400000 + i, Currency = 1, At = now.AddDays(-2).Ticks,
			Items = Enumerable.Range(0, 15).ToDictionary(k => $"{400000 + i}-Item {k}", k => new { Cents = 3 + k, Kind = 1 })
		})));

		File.WriteAllText(Path.Combine(config, ".appnames.json"), JsonSerializer.Serialize(
			Enumerable.Range(0, 3500).ToDictionary(i => (500000 + i).ToString(CultureInfo.InvariantCulture), i => $"Some Game Called Number {i}"),
			new JsonSerializerOptions { WriteIndented = true }));

		// ── what the app holds is read from this folder, not one a check before used ──
		Type pb = typeof(GamerFarm.PriceBook);
		pb.GetField("_loaded", Any)!.SetValue(null, false);
		((System.Collections.IDictionary) pb.GetField("Cache", Any)!.GetValue(null)!).Clear();
		pb.GetField("_lastSave", Any)!.SetValue(null, DateTime.MinValue);
		typeof(GamerFarm.Core.MarketQuotes).GetField("_quotes", Any)!.SetValue(null, null);
		typeof(GamerFarm.Core.SparePrices).GetField("_games", Any)!.SetValue(null, null);
		Type names = typeof(GamerFarm.Core.GameNames);
		names.GetField("_loaded", Any)!.SetValue(null, false);
		((System.Collections.IDictionary) names.GetField("Known", Any)!.GetValue(null)!).Clear();
		Type? walletRate = App.GetType("GamerFarm.Core.WalletRate");
		walletRate?.GetField("_samples", Any)?.SetValue(null, null);
		Type? disk = App.GetType("GamerFarm.Core.DiskWrites");   // 2.1.0 only
		disk?.GetMethod("Reset", Any)?.Invoke(null, []);

		// 2.1.1: the play-time files saved on the minute's timer - the lifetime totals and the day-by-day history - for three
		// accounts farming, as on the home server, and the currency rates learned from each quote.
		Type life = typeof(GamerFarm.Core.Lifetime), history = typeof(GamerFarm.Core.History);
		ForgetPlay();

		// 2.1.1: the app's clock for the saves that wait (DiskWrites.Clock) - told the hour's time. Without it (2.1.0) the
		// minute's saves are let go every minute, as they were.
		PropertyInfo? clock = disk?.GetProperty("Clock", Any);
		DateTime simNow = now;
		object? clockBefore = clock?.GetValue(null);
		clock?.SetValue(null, (Func<DateTime>) (() => simNow));

		// ── the pretend market ──
		int changed = 0;

		string Page(IEnumerable<(string Hash, int Cents)> items, string kind) => JsonSerializer.Serialize(new {
			success = true, start = 0, pagesize = 100, total_count = items.Count(),
			results = items.Select(i => new Dictionary<string, object> {
				["hash_name"] = i.Hash, ["sell_listings"] = 25, ["sell_price"] = i.Cents,
				["asset_description"] = new Dictionary<string, object> { ["type"] = kind, ["appid"] = 753 }
			})
		});

		// A tenth of the prices have moved since they were last asked.
		int Cents(int seed) => 3 + (seed % 300) + ((rng.Next(0, 10) == 0) ? ++changed % 3 + 1 : 0);

		Task<(string? Json, bool Asked)> Market(string path, CancellationToken ct) {
			if (path.Contains("priceoverview", StringComparison.Ordinal)) {
				return Task.FromResult<(string?, bool)>(("{\"success\":true,\"lowest_price\":\"CDN$ 0.57\",\"volume\":\"16\",\"median_price\":\"CDN$ 0.58\"}", true));
			}

			System.Text.RegularExpressions.Match game = System.Text.RegularExpressions.Regex.Match(path, @"app_(\d+)");
			uint app = game.Success ? uint.Parse(game.Groups[1].Value, CultureInfo.InvariantCulture) : 999;

			return Task.FromResult<(string?, bool)>((Page(Enumerable.Range(0, 15).Select(k => ($"{app}-Item {k}", Cents(k))), "Set Game Trading Card"), true));
		}

		Task<string?> SetMarket(string path, CancellationToken ct) {
			System.Text.RegularExpressions.Match game = System.Text.RegularExpressions.Regex.Match(path, @"category_Game=app_(\d+)");
			string json = game.Success
				? Page(Enumerable.Range(1, 10).Select(c => ($"{game.Groups[1].Value}-Card {c}", Cents(c))), $"Set Game {game.Groups[1].Value} Trading Card")
				: Page(Enumerable.Range(0, 10).Select(c => ($"{210000 + rng.Next(0, 5000)}-Walk Card {c}", 3 + c)), "Walk Game Trading Card");

			// As the app's own request does (SetFinder.MarketAsync): every page's prices go into the price book too.
			GamerFarm.PriceBook.Learn(753, json, 1);

			return Task.FromResult<string?>(json);
		}

		string[] accounts = ["harness-a", "harness-b", "harness-c"];

		Func<string, CancellationToken, Task<(string?, bool)>> marketBefore = GamerFarm.Core.SparePrices.Get;
		GamerFarm.Core.SparePrices.Get = Market;
		GamerFarm.Core.SetFinder finder = new(Path.Combine(state, "setfinder.json"), SetMarket);

		// ── counting what's written ──
		Dictionary<string, FileTally> tally = new(StringComparer.Ordinal), hour = tally;
		Dictionary<string, (long Length, DateTime At)> seen = [];
		bool started = false;

		void Look() {
			foreach (string f in Directory.EnumerateFiles(config, "*", SearchOption.AllDirectories)) {
				FileInfo info = new(f);

				// A write's own temporary copy (it's the file it becomes that counts), or one gone already.
				if (f.EndsWith(".tmp", StringComparison.Ordinal) || !info.Exists) {
					continue;
				}

				string rel = Path.GetRelativePath(config, f).Replace('\\', '/');
				(long Length, DateTime At) was = seen.GetValueOrDefault(rel, (-1, DateTime.MinValue));
				(long, DateTime) is_ = (info.Length, info.LastWriteTimeUtc);

				if (was == is_) {
					continue;
				}

				seen[rel] = is_;

				if (was.Length < 0 && !started) {
					continue;   // the folder as it started
				}

				if (!tally.TryGetValue(rel, out FileTally? t)) {
					tally[rel] = t = new FileTally();
				}

				t.Writes++;
				t.Bytes += rel.EndsWith(".journal", StringComparison.Ordinal) && (was.Length >= 0) && (info.Length >= was.Length) ? info.Length - was.Length : info.Length;
			}
		}

		Look();
		started = true;

		// ── the hour ──
		try {
			int step = 0;
			DateTime lastPriceSave = DateTime.MinValue, lastNameSave = DateTime.MinValue, lastTick = now, lastPlay = now;

			async Task Next(Func<Task> lookup) {
				DateTime at = now.AddSeconds(10 * step);
				simNow = at;

				// A minute of play on each account: the lifetime totals and the history, as the heartbeat and History's minute
				// timer do.
				if (at - lastPlay >= TimeSpan.FromMinutes(1)) {
					lastPlay = at;

					if (clock == null) {
						life.GetField("_lastSave", Any)!.SetValue(null, DateTime.MinValue);   // 2.1.0: its minute is up
					}

					foreach (string a in accounts) {
						GamerFarm.Core.Lifetime.Add(a, 1, 2);
						GamerFarm.Core.History.AddPlay(a, 1, [730u, 440u]);
					}

					history.GetMethod("Tick", Any)!.Invoke(null, []);
				}

				// The time that would have passed: the price book's 30-second save, the names' 5 minutes, the minute's saves.
				if (at - lastPriceSave >= TimeSpan.FromSeconds(30)) {
					pb.GetField("_lastSave", Any)!.SetValue(null, DateTime.MinValue);
					lastPriceSave = at;
				}

				if (at - lastNameSave >= TimeSpan.FromMinutes(5)) {
					names.GetField("_learnedSavedAt", Any)!.SetValue(null, DateTime.MinValue);
					lastNameSave = at;
				}

				await lookup();

				if (step % 10 == 0) {
					GamerFarm.Core.GameNames.Learn((uint) (600000 + step), $"A Game Learned At Step {step}");
				}

				if ((disk != null) && (at - lastTick >= TimeSpan.FromMinutes(1))) {
					disk.GetMethod("Tick", Any)!.Invoke(null, [at]);
					lastTick = at;
				}

				step++;
				Look();
			}

			for (int quarter = 0; step < lookups; quarter++) {
				// The set finder's batch: up to 40 requests at once.
				GamerFarm.Core.SetFinder.Batch batch = await finder.BatchAsync(now.AddSeconds(10 * step), CancellationToken.None);

				for (int r = 0; (r < Math.Max(1, batch.Requests)) && (step < lookups); r++) {
					await Next(static () => Task.CompletedTask);
				}

				for (int i = 0; (i < 50) && (step < lookups); i++) {
					int pick = i % 25;

					if (pick < 15) {
						// An inventory search: 100 prices of one game's items.
						uint app = (uint) (100000 + rng.Next(0, 2800));
						await Next(() => {
							GamerFarm.PriceBook.Learn(753, Page(Enumerable.Range(0, 100).Select(c => ($"{app}-Card {c % 10}{(c >= 10 ? $" {c}" : "")}", Cents(c))), "Game Trading Card"), 1);

							return Task.CompletedTask;
						});
					} else if (pick < 21) {
						// One item in the wallet's own currency (Canadian dollars, as the home server's accounts).
						int item = rng.Next(0, 2000);
						await Next(async () => {
							await GamerFarm.Core.MarketQuotes.FetchAsync($"{100000 + item}-Card 1", 20, CancellationToken.None);

							// Priced both ways, as an item the dollar shortlist holds is: a currency rate learned (MarketQuotes.FetchAsync).
							GamerFarm.Core.WalletRate.Observe(20, $"{100000 + item}-Card 1", 50, 70, simNow);
						});
					} else {
						// A spare-item game search.
						uint app = (uint) (400000 + rng.Next(0, 80));
						await Next(async () => await GamerFarm.Core.SparePrices.PriceGameAsync(app, CancellationToken.None));
					}
				}
			}

			// ── the way out ──
			hour = tally;
			HourOps = Ops(disk);
			HourOpsByGroup = disk?.GetMethod("OpsByGroup", Any)?.Invoke(null, []) as Dictionary<string, (int Saves, int Syncs, int Renames)>;
			tally = new Dictionary<string, FileTally>(StringComparer.Ordinal);
			GamerFarm.Core.BotManager.Flush();
			Look();
			WayOutOps = Ops(disk) is { } all && HourOps is { } h ? (all.Saves - h.Saves, all.Syncs - h.Syncs, all.Renames - h.Renames) : null;
		} finally {
			GamerFarm.Core.SparePrices.Get = marketBefore;

			if (clock != null) {
				clock.SetValue(null, clockBefore);
			}
		}

		return (hour, tally);
	}

	/// <summary>2.1.1: the app's own count of saves, file syncs and renames in the hour, and on the way out after it (null
	/// for a version that doesn't count them).</summary>
	public static (int Saves, int Syncs, int Renames)? HourOps { get; private set; }

	public static (int Saves, int Syncs, int Renames)? WayOutOps { get; private set; }

	/// <summary>2.1.1: the hour's saves, syncs and renames by group ("prices", "history", ...).</summary>
	public static Dictionary<string, (int Saves, int Syncs, int Renames)>? HourOpsByGroup { get; private set; }

	/// <summary>2.1.1: the groups of the play-time files the three accounts' farming writes - not the pricing's.</summary>
	public static readonly string[] PlayGroups = ["history", "lifetime", "lifetime-games", "farm-totals"];

	private static (int Saves, int Syncs, int Renames)? Ops(Type? disk) =>
		disk?.GetMethod("Ops", Any)?.Invoke(null, []) is ValueTuple<int, int, int> t ? (t.Item1, t.Item2, t.Item3) : null;

	/// <summary>2.1.1: the lifetime totals and the history forgotten - read again from the config folder in use next time
	/// (this run's, or the real one after it).</summary>
	public static void ForgetPlay() {
		Type life = typeof(GamerFarm.Core.Lifetime), history = typeof(GamerFarm.Core.History);
		((System.Collections.IDictionary) life.GetField("Minutes", Any)!.GetValue(null)!).Clear();
		((System.Collections.IDictionary) life.GetField("GameMinutes", Any)!.GetValue(null)!).Clear();
		life.GetField("_loaded", Any)!.SetValue(null, false);
		life.GetField("_loadFailed", Any)!.SetValue(null, false);
		((System.Collections.IDictionary) history.GetField("Days", Any)!.GetValue(null)!).Clear();
		((System.Collections.Generic.ICollection<string>) history.GetField("Dirty", Any)!.GetValue(null)!).Clear();
		history.GetField("_loaded", Any)!.SetValue(null, false);
	}

	/// <summary>A line per file, the biggest first, and the total.</summary>
	public static string Report(Dictionary<string, FileTally> tally) {
		System.Text.StringBuilder sb = new();

		foreach ((string file, FileTally t) in tally.OrderByDescending(static kv => kv.Value.Bytes)) {
			sb.AppendLine(CultureInfo.InvariantCulture, $"  {file,-32} {t.Writes,5} writes  {t.Bytes / 1024.0,10:0.0} KB");
		}

		sb.AppendLine(CultureInfo.InvariantCulture, $"  {"total",-32} {tally.Values.Sum(static t => t.Writes),5} writes  {tally.Values.Sum(static t => t.Bytes) / 1024.0,10:0.0} KB");

		return sb.ToString();
	}
}
