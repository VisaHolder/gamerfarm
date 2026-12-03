using System.Reflection;
using System.Text.Json;
using GamerFarm.Core;

/// <summary>
/// 2.1.0: fewer writes to disk - the big caches add lines to a journal instead of being written whole, nothing is written
/// that didn't change, the way out writes what's still waiting, and nothing is lost between a save and the next start.
/// 2.1.1: and fewer saves - the journals' lines and the state files on a timer go every 5 minutes, and an hour of busy
/// pricing makes at most <see cref="HourLimitOps"/> file syncs and renames.
/// </summary>
static class DiskWriteChecks {
	private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

	/// <summary>An hour of pricing writes at most this much (it was ~200 MB before 2.1.0 - see notes-210.md).</summary>
	public const long HourLimitBytes = 4L * 1024 * 1024;

	/// <summary>2.1.1: an hour of pricing, with three accounts farming, makes at most this many file syncs and renames
	/// together (it was about 400 in 2.1.0 - see notes-211.md).</summary>
	public const int HourLimitOps = 20;

	/// <summary>2.1.1: the play time of three accounts - the history and the two lifetime files, each written whole every 5
	/// minutes (a sync and a rename each): 3 × 12 × 2, and a few spare.</summary>
	public const int HourLimitPlayOps = 80;

	/// <summary>2.1.1: a file saved on the 5-minute round is written at most this often in the hour (12, and one spare).</summary>
	public const int HourLimitRounds = 13;

	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
		bool suppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;

		try {
			Journal(Check);
			Unchanged(Check);
			await HourAsync(Check);
		} finally {
			GamerFarm.Log.Suppressed = suppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			GamerFarm.Config.Live.Global = liveBefore;
			DiskWriteHarness.PricingRun.ForgetPlay();
			WalletRate.Reset();

			// Read again from the real folder by whatever check comes next.
			typeof(GamerFarm.PriceBook).GetField("_loaded", Any)!.SetValue(null, false);
			((System.Collections.IDictionary) typeof(GamerFarm.PriceBook).GetField("Cache", Any)!.GetValue(null)!).Clear();
			typeof(MarketQuotes).GetField("_quotes", Any)!.SetValue(null, null);
			typeof(SparePrices).GetField("_games", Any)!.SetValue(null, null);
			typeof(GameNames).GetField("_loaded", Any)!.SetValue(null, false);
		}
	}

	private static string Temp(string what) {
		string dir = Path.Combine(Path.GetTempPath(), $"nf-{what}-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(dir);

		return dir;
	}

	// ── the journal on its own ───────────────────────────────────────────────
	private static void Journal(Action<string, bool, string> Check) {
		string dir = Temp("journal");

		try {
			string snap = Path.Combine(dir, "cache.json");
			File.WriteAllText(snap, "{\"a\":1,\"b\":2}");
			DateTime clock = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
			CacheJournal j = new(snap) { Clock = () => clock };
			(string? text, List<(string Key, string? Json)> changes) = j.Read();
			Dictionary<string, string> held = new(StringComparer.Ordinal) { ["a"] = "1", ["b"] = "2" };
			j.Loaded(held);
			int snapshots = 0;
			string Whole() {
				snapshots++;

				return JsonSerializer.Serialize(held.ToDictionary(static kv => kv.Key, static kv => JsonDocument.Parse(kv.Value).RootElement));
			}

			Check("journal: the snapshot is read as it is, no journal yet", (text == "{\"a\":1,\"b\":2}") && (changes.Count == 0), $"{text} {changes.Count}");
			Check("journal: nothing changed - nothing written, not even a journal", (j.Save(held, Whole) == 0) && !File.Exists(j.JournalPath), "");

			held["a"] = "5";
			held["c"] = "{\"x\":1}";
			held.Remove("b");
			long added = j.Save(held, Whole);
			Check("journal: a change waits in memory - nothing written until the round of saves (2.1.1)", (added > 0) && j.Pending && !File.Exists(j.JournalPath), "");
			Check("journal: the round writes what waited, in one go", (j.Write() > 0) && !j.Pending && (j.Write() == 0), "");
			string snapBefore = File.ReadAllText(snap);
			Check("journal: a change is lines added to the journal, the snapshot left alone",
				(added > 0) && (snapshots == 0) && (snapBefore == "{\"a\":1,\"b\":2}") && (File.ReadAllLines(j.JournalPath).Length == 4), File.ReadAllText(j.JournalPath));

			long length = new FileInfo(j.JournalPath).Length;
			Check("journal: the same again - nothing written", (j.Save(held, Whole) == 0) && (new FileInfo(j.JournalPath).Length == length), "");

			// A start: the snapshot, then the journal over it.
			Dictionary<string, string> Replayed(CacheJournal fresh) {
				(string? t, List<(string Key, string? Json)> c) = fresh.Read();
				Dictionary<string, string> back = t == null ? [] : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(t)!.ToDictionary(static kv => kv.Key, static kv => kv.Value.GetRawText(), StringComparer.Ordinal);

				foreach ((string k, string? v) in c) {
					if (v == null) {
						back.Remove(k);
					} else {
						back[k] = v;
					}
				}

				return back;
			}

			bool Same(Dictionary<string, string> a, Dictionary<string, string> b) => (a.Count == b.Count) && a.All(kv => b.TryGetValue(kv.Key, out string? v) && (v == kv.Value));
			Check("journal: read back after a restart - every change, the gone key gone", Same(Replayed(new CacheJournal(snap)), held), string.Join(",", Replayed(new CacheJournal(snap))));

			// A power cut in the middle of a line: that line is skipped, and the next one starts on a line of its own.
			File.AppendAllText(j.JournalPath, "{\"k\":\"d\",\"v\":12");
			CacheJournal after = new(snap) { Clock = () => clock };
			Dictionary<string, string> torn = Replayed(after);
			after.Loaded(torn);
			Check("journal: a line cut off by a power cut is skipped, the rest kept", Same(torn, held), string.Join(",", torn));
			held["e"] = "7";
			after.Save(held, Whole);
			after.Write();
			Check("journal: the line after a cut-off one is read - it starts on its own line", Same(Replayed(new CacheJournal(snap)), held), File.ReadAllText(j.JournalPath));

			// Once a day: the whole snapshot again, the journal starts over.
			clock = clock.AddDays(1).AddMinutes(1);
			held["f"] = "8";
			after.Save(held, Whole);
			Check("journal: a day on, the next change writes the snapshot whole and starts the journal over",
				(snapshots == 1) && (File.ReadAllLines(after.JournalPath).Length == 1) && Same(Replayed(new CacheJournal(snap)), held), File.ReadAllText(after.JournalPath));

			// A stop between the new snapshot and the journal starting over: the old journal names the old snapshot - ignored.
			string journalNow = File.ReadAllText(after.JournalPath);
			held["g"] = "9";
			after.Save(held, Whole);
			after.Write();
			string stale = File.ReadAllText(after.JournalPath);
			held["a"] = "100";
			after.Save(held, Whole, compact: true);
			File.WriteAllText(after.JournalPath, stale);   // as if the stop came before the journal started over
			Dictionary<string, string> afterStop = Replayed(new CacheJournal(snap));
			Check("journal: a journal for an older snapshot is never replayed over the newer one", Same(afterStop, held) && (afterStop["a"] == "100"), string.Join(",", afterStop));
			_ = journalNow;

			// 2.1.1: lines still waiting when the whole snapshot is written are in it - not written to the new journal after.
			held["p"] = "11";
			after.Save(held, Whole);
			held["q"] = "12";
			after.Save(held, Whole, compact: true);
			Check("journal: lines waiting when the snapshot is written whole go in it, and none are left waiting",
				!after.Pending && (File.ReadAllLines(after.JournalPath).Length == 1) && Same(Replayed(new CacheJournal(snap)), held), File.ReadAllText(after.JournalPath));

			// 2.1.1: a pile of waiting lines is written without waiting for the round.
			for (int i = 0; i < 4000; i++) {
				held[$"big{i}"] = $"\"{new string('x', 60)}{i}\"";
			}

			after.Save(held, Whole);
			Check("journal: a quarter of a megabyte waiting is written straight away", !after.Pending && Same(Replayed(new CacheJournal(snap)), held), $"{after.JournalBytes}");

			for (int i = 0; i < 4000; i++) {
				held.Remove($"big{i}");
			}

			after.Save(held, Whole, compact: true);

			// Something else put a snapshot there (a restore): the next save writes what's held whole.
			CacheJournal mine = new(snap) { Clock = () => clock };
			mine.Read();
			mine.Loaded(held);
			File.WriteAllText(snap, "{\"z\":1}");
			File.SetLastWriteTimeUtc(snap, DateTime.UtcNow.AddMinutes(5));
			held["h"] = "10";
			int was = snapshots;
			mine.Save(held, Whole);
			Check("journal: a snapshot written by something else is noticed - what's held is written whole", (snapshots == was + 1) && Same(Replayed(new CacheJournal(snap)), held), File.ReadAllText(snap));
		} finally {
			TestTemp.Gone(dir);
		}
	}

	// ── nothing written that didn't change ───────────────────────────────────
	private static void Unchanged(Action<string, bool, string> Check) {
		string dir = Temp("unchanged");

		try {
			string file = Path.Combine(dir, "same.json");
			GamerFarm.AtomicFile.Write(file, "{\"x\":1}");
			DateTime first = DateTime.UtcNow.AddMinutes(-10);
			File.SetLastWriteTimeUtc(file, first);
			(long _, int writes, int skipped) = DiskWrites.Of("same");
			GamerFarm.AtomicFile.Write(file, "{\"x\":1}");
			(long _, int writes2, int skipped2) = DiskWrites.Of("same");
			Check("unchanged: a file saved with exactly what it holds is not written again",
				(File.GetLastWriteTimeUtc(file) == first) && (writes2 == writes) && (skipped2 == skipped + 1), $"{writes}->{writes2} skipped {skipped}->{skipped2}");
			GamerFarm.AtomicFile.Write(file, "{\"x\":2}");
			Check("unchanged: ...and one with something new is", (File.ReadAllText(file) == "{\"x\":2}") && (File.GetLastWriteTimeUtc(file) > first), "");
			GamerFarm.AtomicFile.WriteAlways(file, "{\"x\":2}");
			File.SetLastWriteTimeUtc(file, first);
			GamerFarm.AtomicFile.WriteAlways(file, "{\"x\":2}");
			Check("unchanged: WriteAlways (a file whose time is read) is written all the same", File.GetLastWriteTimeUtc(file) > first, "");
			Check("disk: files are counted by name - prices.json and prices.journal are 'prices'",
				(DiskWrites.GroupOf("/c/state/prices.json") == "prices") && (DiskWrites.GroupOf("/c/state/prices.journal") == "prices")
				&& (DiskWrites.GroupOf("/c/.appnames.json") == "appnames") && (DiskWrites.GroupOf("/c/state/history/2026-12.json") == "history")
				&& (DiskWrites.GroupOf("/c/state/cheevo-new.json") == "cheevo-new"), DiskWrites.GroupOf("/c/state/prices.journal"));
		} finally {
			TestTemp.Gone(dir);
		}
	}

	// ── an hour of pricing ───────────────────────────────────────────────────
	private static async Task HourAsync(Action<string, bool, string> Check) {
		string root = Temp("pricing-hour");

		try {
			DiskWrites.Reset();
			(Dictionary<string, DiskWriteHarness.PricingRun.FileTally> tally, Dictionary<string, DiskWriteHarness.PricingRun.FileTally> wayOut) = await DiskWriteHarness.PricingRun.RunAsync(root);
			long total = tally.Values.Sum(static t => t.Bytes);
			Console.Write(DiskWriteHarness.PricingRun.Report(tally));
			Console.Write("  the way out after it:" + Environment.NewLine + DiskWriteHarness.PricingRun.Report(wayOut));
			int Whole(string file) => tally.TryGetValue(file, out DiskWriteHarness.PricingRun.FileTally? t) ? t.Writes : 0;
			Check($"pricing hour: 360 lookups write under {HourLimitBytes / (1024 * 1024)} MB in all", total < HourLimitBytes, $"{total / 1024} KB");

			// 2.1.1: the number of saves, which on the home server cost the disk more than their size.
			(int Saves, int Syncs, int Renames) ops = DiskWriteHarness.PricingRun.HourOps ?? (-1, -1, -1);
			Console.WriteLine($"  the hour: {ops.Saves} saves, {ops.Syncs} file syncs, {ops.Renames} renames");
			Dictionary<string, (int Saves, int Syncs, int Renames)> byGroup = DiskWriteHarness.PricingRun.HourOpsByGroup ?? [];
			int pricingOps = byGroup.Where(static kv => !DiskWriteHarness.PricingRun.PlayGroups.Contains(kv.Key, StringComparer.OrdinalIgnoreCase)).Sum(static kv => kv.Value.Syncs + kv.Value.Renames);
			int playOps = byGroup.Where(static kv => DiskWriteHarness.PricingRun.PlayGroups.Contains(kv.Key, StringComparer.OrdinalIgnoreCase)).Sum(static kv => kv.Value.Syncs + kv.Value.Renames);
			Check($"pricing hour (2.1.1): the pricing makes at most {HourLimitOps} file syncs and renames together in the hour (it was about 280)",
				(byGroup.Count > 0) && (pricingOps <= HourLimitOps), $"{pricingOps}: {string.Join(", ", byGroup.Where(static kv => kv.Value.Syncs + kv.Value.Renames > 0).Select(static kv => $"{kv.Key} {kv.Value.Syncs}+{kv.Value.Renames}"))}");
			Check($"pricing hour (2.1.1): the three accounts' play time - history and lifetime totals - at most {HourLimitPlayOps} syncs and renames (it was about 360)",
				playOps <= HourLimitPlayOps, $"{playOps}");
			List<string> often = [.. tally.Where(static kv => kv.Value.Writes > HourLimitRounds).Select(static kv => $"{kv.Key} {kv.Value.Writes}")];
			Check($"pricing hour (2.1.1): no file is written more than {HourLimitRounds} times in the hour (every 5 minutes) - journals, history, lifetime totals, currency rates",
				often.Count == 0, string.Join(", ", often));
			Check("pricing hour (2.1.1): the play time is still saved during the hour, not only on the way out",
				(tally.GetValueOrDefault("state/lifetime.json")?.Writes ?? 0) >= 10 && (tally.GetValueOrDefault("state/history/" + DateTime.Now.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) + ".json")?.Writes ?? 0) >= 10,
				string.Join(", ", tally.Where(static kv => kv.Key.Contains("lifetime", StringComparison.Ordinal) || kv.Key.Contains("history", StringComparison.Ordinal)).Select(static kv => $"{kv.Key} {kv.Value.Writes}")));
			Check("pricing hour (2.1.1): the set finder's journal is a few cards a line, not whole games (it was 131 KB)",
				(tally.GetValueOrDefault("state/setfinder.journal")?.Bytes ?? 0) < 64 * 1024, $"{(tally.GetValueOrDefault("state/setfinder.journal")?.Bytes ?? 0) / 1024} KB");
			Check("pricing hour: the price book, set finder, quotes, spare prices and names are never written whole - only their journals",
				(Whole("state/prices.json") + Whole("state/setfinder.json") + Whole("state/marketquotes.json") + Whole("state/spareprices.json") + Whole(".appnames.json")) == 0,
				string.Join(", ", tally.Where(static kv => kv.Key.EndsWith(".json", StringComparison.Ordinal)).Select(static kv => $"{kv.Key} {kv.Value.Writes}")));
			Check("pricing hour: the price book's journal is added to at most twice a minute (it was the whole 2.5 MB file every 30 seconds)",
				(tally.GetValueOrDefault("state/prices.journal")?.Writes ?? 0) <= 130, $"{tally.GetValueOrDefault("state/prices.journal")?.Writes}");
			Check("pricing hour: the market quotes' journal at most once per quote", (tally.GetValueOrDefault("state/marketquotes.journal")?.Writes ?? 0) <= 75, $"{tally.GetValueOrDefault("state/marketquotes.journal")?.Writes}");

			string line = DiskWrites.HourLine();
			Check("disk: the hour's line says how much went where, in how many saves, syncs and renames",
				line.StartsWith("disk: ", StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.IsMatch(line, @" written in \d+ saves in the last hour \(")
				&& line.Contains("prices ", StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.IsMatch(line, @"; \d+ syncs, \d+ renames"), line);

			// ── nothing lost: what the app held at the end is what the next start reads ──
			Type pb = typeof(GamerFarm.PriceBook);
			Dictionary<string, string> Book() {
				System.Collections.IDictionary cache = (System.Collections.IDictionary) pb.GetField("Cache", Any)!.GetValue(null)!;
				Dictionary<string, string> all = [];

				foreach (System.Collections.DictionaryEntry e in cache) {
					all[(string) e.Key] = JsonSerializer.Serialize(e.Value);
				}

				return all;
			}

			Dictionary<string, string> held = Book();
			int lifetimeHeld = Lifetime.For("harness-a");
			double historyHeld = History.MinutesOver(1, ["harness-a"]);
			GamerFarm.Core.MarketQuote? quote = MarketQuotes.Of("100005-Card 1", 20);
			SparePrices.Game? spare = SparePrices.Cached(400003);
			string? name = GameNames.IsKnown(600050) ? GameNames.Of(600050) : null;

			pb.GetField("_loaded", Any)!.SetValue(null, false);
			((System.Collections.IDictionary) pb.GetField("Cache", Any)!.GetValue(null)!).Clear();
			typeof(MarketQuotes).GetField("_quotes", Any)!.SetValue(null, null);
			typeof(SparePrices).GetField("_games", Any)!.SetValue(null, null);
			typeof(GameNames).GetField("_loaded", Any)!.SetValue(null, false);
			((System.Collections.IDictionary) typeof(GameNames).GetField("Known", Any)!.GetValue(null)!).Clear();

			pb.GetMethod("Load", Any)!.Invoke(null, []);
			Dictionary<string, string> back = Book();
			// The same price, and its time no more than the price book lets lag (a price asked again that came back the same is
			// written down again only once it's that much newer - see PriceBook.Worth).
			long lag = (long) typeof(GamerFarm.PriceBook).GetField("RewriteAfterSeconds", Any)!.GetValue(null)!;
			bool Kept(string had, string now) {
				using JsonDocument a = JsonDocument.Parse(had), b = JsonDocument.Parse(now);

				return (a.RootElement.GetProperty("Usd").GetDecimal() == b.RootElement.GetProperty("Usd").GetDecimal())
					&& (a.RootElement.GetProperty("At").GetInt64() - b.RootElement.GetProperty("At").GetInt64() is >= 0 and var behind) && (behind < lag);
			}

			List<string> lost = [.. held.Where(kv => !back.TryGetValue(kv.Key, out string? v) || !Kept(kv.Value, v)).Select(static kv => kv.Key).Take(5)];
			int exact = held.Count(kv => back.TryGetValue(kv.Key, out string? v) && (v == kv.Value));
			Check("no loss: every price held at the way out is read back at the next start (snapshot + journal) - the same price, its time at most 6 hours behind",
				(held.Count > 28000) && (back.Count == held.Count) && (lost.Count == 0), $"{held.Count} held, {back.Count} back, {exact} exactly; {string.Join(" | ", lost)}");
			Check("no loss: the market quotes, spare-item prices and game names too",
				(quote != null) && (MarketQuotes.Of("100005-Card 1", 20) == quote) && (spare != null) && (SparePrices.Cached(400003) is { } s && s.At == spare.At && s.Items.Count == spare.Items.Count)
				&& (name != null) && (GameNames.Of(600050) == name), $"{quote} {spare?.At} {name}");

			DiskWriteHarness.PricingRun.ForgetPlay();
			Check("no loss (2.1.1): the lifetime totals and the day's history read back what was counted, up to the way out",
				(lifetimeHeld >= 59) && (Lifetime.For("harness-a") == lifetimeHeld) && (historyHeld >= 59) && (History.MinutesOver(1, ["harness-a"]) == historyHeld),
				$"lifetime {lifetimeHeld} -> {Lifetime.For("harness-a")}, history {historyHeld} -> {History.MinutesOver(1, ["harness-a"])}");
			WalletRate.Reset();
			Check("no loss (2.1.1): the currency rate learned in the hour is read back", WalletRate.Learned(20, DateTime.UtcNow) is double, "");

			GamerFarm.Core.SetFinder again = new(Path.Combine(root, "config", "state", "setfinder.json"), static (_, _) => Task.FromResult<string?>(null));
			Check("no loss: the set finder reads back the sets the hour read", again.Known(DateTime.UtcNow).Count > 0 && again.Covered(DateTime.UtcNow).Checked > 0,
				$"{again.Known(DateTime.UtcNow).Count} known, {again.Covered(DateTime.UtcNow).Checked} checked");

			// ── the way out writes what's waiting ──
			GamerFarm.PriceBook.Learn(753, JsonSerializer.Serialize(new { success = true, total_count = 1, results = new[] { new { hash_name = "777-Way Out Card", sell_listings = 3, sell_price = 42 } } }), 1);
			long journalBefore = new FileInfo(Path.Combine(root, "config", "state", "prices.journal")).Length;
			pb.GetField("_lastSave", Any)!.SetValue(null, DateTime.UtcNow);   // the 30 seconds not up: it waits
			GamerFarm.PriceBook.Learn(753, JsonSerializer.Serialize(new { success = true, total_count = 1, results = new[] { new { hash_name = "777-Way Out Card 2", sell_listings = 3, sell_price = 43 } } }), 1);
			GamerFarm.PriceBook.Save();   // 2.1.1: even saved, it waits in memory for the round
			bool waited = new FileInfo(Path.Combine(root, "config", "state", "prices.journal")).Length == journalBefore
				&& !File.ReadAllText(Path.Combine(root, "config", "state", "prices.journal")).Contains("Way Out Card", StringComparison.Ordinal);
			BotManager.Flush();
			pb.GetField("_loaded", Any)!.SetValue(null, false);
			((System.Collections.IDictionary) pb.GetField("Cache", Any)!.GetValue(null)!).Clear();
			Check("way out: a price still waiting for its save is written by the way out, and read at the next start",
				waited && (GamerFarm.PriceBook.Known(753, "777-Way Out Card 2") == 0.43m), $"waited {waited}, read back {GamerFarm.PriceBook.Known(753, "777-Way Out Card 2")}");
		} finally {
			TestTemp.Gone(root);
		}
	}
}
