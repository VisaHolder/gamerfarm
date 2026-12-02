using System.Globalization;

namespace GamerFarm.Core;

/// <summary>
/// 2.1.0: what gamer.farm writes to disk, and the saves that wait for it.
/// </summary>
/// <remarks>
/// <para>
/// Counted: every file written whole (<see cref="AtomicFile"/>), every line added to a cache's journal
/// (<see cref="CacheJournal"/>) and to the log. Once an hour a DEBUG line says how much went where - "disk: 3.1 MB written
/// in the last hour (prices 2.0 MB, setfinder 0.8 MB, ...)" - so what the app costs a cheap disk can be read off the log.
/// Grouped by file name without its extension: prices.json and prices.journal are both "prices".
/// </para>
/// <para>
/// The saves that wait: a cache that changes all the time (prices, the set finder, market quotes) marks itself changed and
/// registers here; once a minute each is asked to write what changed, and on the way out (<see cref="FlushAll"/>, from
/// <see cref="BotManager.Flush"/>) everything still waiting is written.
/// </para>
/// </remarks>
public static class DiskWrites {
	private sealed class Tally {
		public long Bytes;
		public int Writes;
		public int Skipped;
	}

	private static readonly Dictionary<string, Tally> Hour = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, Tally> Total = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Lock Gate = new();
	private static DateTime _hourFrom = DateTime.UtcNow;

	private static readonly List<(string Name, Action<bool> Flush)> Savers = [];
	private static readonly Lock SaversGate = new();

	/// <summary>How often the waiting saves are written.</summary>
	public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

	/// <summary>A file written: <paramref name="bytes"/> more for its group.</summary>
	public static void Count(string path, long bytes) {
		string group = GroupOf(path);

		lock (Gate) {
			foreach (Dictionary<string, Tally> d in (Dictionary<string, Tally>[]) [Hour, Total]) {
				if (!d.TryGetValue(group, out Tally? t)) {
					d[group] = t = new Tally();
				}

				t.Bytes += bytes;
				t.Writes++;
			}
		}
	}

	/// <summary>A save that found the file already holding exactly that - not written.</summary>
	public static void Unchanged(string path) {
		string group = GroupOf(path);

		lock (Gate) {
			foreach (Dictionary<string, Tally> d in (Dictionary<string, Tally>[]) [Hour, Total]) {
				if (!d.TryGetValue(group, out Tally? t)) {
					d[group] = t = new Tally();
				}

				t.Skipped++;
			}
		}
	}

	/// <summary>"prices" for config/state/prices.json and prices.journal, "appnames" for .appnames.json, "history" for
	/// anything in state/history, "log" for the day's log.</summary>
	public static string GroupOf(string path) {
		string name = Path.GetFileName(path);
		string dir = Path.GetFileName(Path.GetDirectoryName(path) ?? "");

		if (dir is "history" or "logs") {
			return dir == "logs" && name.StartsWith("stats", StringComparison.OrdinalIgnoreCase) ? "stats" : dir == "logs" ? "log" : dir;
		}

		while (Path.HasExtension(name) && Path.GetExtension(name) is ".json" or ".journal" or ".tmp" or ".log" or ".dat" or ".txt") {
			name = Path.GetFileNameWithoutExtension(name);
		}

		return name.TrimStart('.');
	}

	/// <summary>Bytes and whole writes for a group since the app started (the checks).</summary>
	public static (long Bytes, int Writes, int Skipped) Of(string group) {
		lock (Gate) {
			return Total.TryGetValue(group, out Tally? t) ? (t.Bytes, t.Writes, t.Skipped) : (0, 0, 0);
		}
	}

	/// <summary>Every group's totals since the app started.</summary>
	public static Dictionary<string, (long Bytes, int Writes, int Skipped)> All() {
		lock (Gate) {
			return Total.ToDictionary(static kv => kv.Key, static kv => (kv.Value.Bytes, kv.Value.Writes, kv.Value.Skipped), StringComparer.OrdinalIgnoreCase);
		}
	}

	/// <summary>Only the checks: start counting from nothing.</summary>
	public static void Reset() {
		lock (Gate) {
			Hour.Clear();
			Total.Clear();
			_hourFrom = DateTime.UtcNow;
		}
	}

	/// <summary>"1.2 MB", "340 KB", "512 B".</summary>
	public static string Size(long bytes) =>
		bytes >= 1024 * 1024 ? (bytes / (1024d * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB"
		: bytes >= 1024 ? (bytes / 1024d).ToString("0", CultureInfo.InvariantCulture) + " KB"
		: bytes.ToString(CultureInfo.InvariantCulture) + " B";

	/// <summary>The hour's line: "disk: 3.1 MB written in the last hour (prices 2.0 MB, setfinder 0.8 MB, ...); 40 saves
	/// skipped as unchanged". The biggest eight groups by name, the rest together.</summary>
	public static string HourLine() {
		lock (Gate) {
			return Line(Hour);
		}
	}

	private static string Line(Dictionary<string, Tally> d) {
		long all = d.Values.Sum(static t => t.Bytes);
		int skipped = d.Values.Sum(static t => t.Skipped);
		List<KeyValuePair<string, Tally>> biggest = [.. d.Where(static kv => kv.Value.Bytes > 0).OrderByDescending(static kv => kv.Value.Bytes).ThenBy(static kv => kv.Key, StringComparer.Ordinal)];
		List<string> parts = [.. biggest.Take(8).Select(static kv => $"{kv.Key} {Size(kv.Value.Bytes)} in {kv.Value.Writes}")];

		if (biggest.Count > 8) {
			parts.Add($"{biggest.Count - 8} others {Size(biggest.Skip(8).Sum(static kv => kv.Value.Bytes))}");
		}

		return $"disk: {Size(all)} written in the last hour" + (parts.Count > 0 ? $" ({string.Join(", ", parts)})" : "")
			+ (skipped > 0 ? $"; {skipped} saves skipped as unchanged" : "");
	}

	// ── the saves that wait ──────────────────────────────────────────────────
	/// <summary>
	/// A save that runs once a minute and on the way out - <paramref name="flush"/> writes what changed (nothing when
	/// nothing did); its argument is true on the way out. Once per name.
	/// </summary>
	public static void Register(string name, Action<bool> flush) {
		lock (SaversGate) {
			if (!Savers.Any(s => s.Name == name)) {
				Savers.Add((name, flush));
			}
		}
	}

	/// <summary>Every waiting save written now. <paramref name="final"/>: on the way out (or before a backup) - the big
	/// journals are compacted too.</summary>
	public static void FlushAll(bool final) {
		List<(string Name, Action<bool> Flush)> now;

		lock (SaversGate) {
			now = [.. Savers];
		}

		foreach ((string name, Action<bool> flush) in now) {
			try {
				flush(final);
			} catch (Exception e) {
				Log.Debug(new Said("couldn't write in {0}: {1}", name, Log.Describe(e)));
			}
		}
	}

	/// <summary>One minute's work: the waiting saves, and once an hour the line about what was written.</summary>
	public static void Tick(DateTime now) {
		FlushAll(final: false);

		string? line = null;

		lock (Gate) {
			if (now - _hourFrom >= TimeSpan.FromHours(1)) {
				line = Line(Hour);
				Hour.Clear();
				_hourFrom = now;
			}
		}

		if (line != null) {
			Log.Debug(line);
		}
	}

	private static int _started;

	/// <summary>The minute's loop, for as long as the app runs. Once.</summary>
	public static void Start() {
		if (Interlocked.Exchange(ref _started, 1) == 1) {
			return;
		}

		lock (Gate) {
			_hourFrom = DateTime.UtcNow;
		}

		_ = Task.Run(static async () => {
			using PeriodicTimer timer = new(Every);

			while (await timer.WaitForNextTickAsync().ConfigureAwait(false)) {
				try {
					Tick(DateTime.UtcNow);
				} catch (Exception e) {
					Log.Debug($"disk: the minute's saves failed: {Log.Describe(e)}");
				}
			}
		});
	}
}
