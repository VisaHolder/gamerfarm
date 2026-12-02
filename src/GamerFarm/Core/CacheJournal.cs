using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GamerFarm.Core;

/// <summary>
/// 2.1.0: a big cache file kept up to date by adding to it, not by writing it out again. The cache's whole file (the
/// snapshot - prices.json, setfinder.json) stays as it was; each change since is one short line added to a journal next
/// to it (prices.journal): <c>{"k":"&lt;key&gt;","v":&lt;value&gt;}</c>, or <c>{"k":"&lt;key&gt;"}</c> for one that's gone.
/// </summary>
/// <remarks>
/// <para>
/// Why: the price book (2.5 MB) was written out whole every 30 seconds while prices came in, and the set finder (1.3 MB)
/// after every batch - on the home server about 1.4 GB a day at file level for a few kilobytes of new prices, and the disk
/// layers under it made that about 26 GB. Now a minute of new prices is a few kilobytes added to the end of the journal.
/// </para>
/// <para>
/// Reading: the snapshot, then every line of the journal over it, in order. A line that can't be read - the last one, cut
/// off by a power cut - is skipped, and the next line added starts on a line of its own.
/// </para>
/// <para>
/// Compacting: once a day (and on the way out when the journal has grown big, or before a backup) the whole snapshot is
/// written again, atomically (<see cref="AtomicFile"/>), and the journal starts over. The journal's first line names the
/// snapshot it goes on top of (a hash of its bytes): a stop between writing the snapshot and starting the journal again
/// leaves a journal naming the old snapshot, which is then ignored - the new snapshot already holds everything in it - and
/// never replayed over newer prices. A snapshot put there by something else (a restore) is noticed the same way.
/// </para>
/// </remarks>
public sealed class CacheJournal {
	public const string Extension = ".journal";

	/// <summary>How often the whole snapshot is written again, at most (expired entries go then).</summary>
	public static readonly TimeSpan CompactEvery = TimeSpan.FromDays(1);

	/// <summary>A journal this big is compacted on the way out - so the next start doesn't read megabytes of lines.</summary>
	public const long BigBytes = 1024 * 1024;

	private readonly string _snapshot, _journal;
	private readonly Lock _gate = new();

	/// <summary>Key → its value's JSON, as on disk (snapshot plus journal) - what each save is compared with.</summary>
	private Dictionary<string, string> _onDisk = new(StringComparer.Ordinal);

	/// <summary>The hash of the snapshot the journal on disk goes on top of; "" when there is none.</summary>
	private string _snapshotId = "";

	/// <summary>The snapshot's size and time as last read or written - another writer (a restore) is seen by a change.</summary>
	private (long Length, DateTime Written) _snapshotStamp;

	private DateTime _compactedAt;
	private long _journalBytes;
	private bool _journalOk;      // the journal on disk is ours, for the snapshot there: lines can go on the end of it
	private bool _needsNewline;   // its last line was cut off

	/// <summary>The clock - the checks move it.</summary>
	public Func<DateTime> Clock { get; set; } = static () => DateTime.UtcNow;

	public CacheJournal(string snapshotPath) {
		_snapshot = snapshotPath;
		_journal = Path.ChangeExtension(snapshotPath, null) + Extension;
	}

	public string SnapshotPath => _snapshot;

	/// <summary>
	/// The journal for <paramref name="path"/>: <paramref name="journal"/> itself, or - the config folder changed since it
	/// was read (only the checks do that) - a new one there, with <paramref name="moved"/> set: its first save writes
	/// everything held, whole, in the new place, as every save did before 2.1.0.
	/// </summary>
	public static CacheJournal Follow(CacheJournal journal, string path, out bool moved) {
		moved = !string.Equals(journal.SnapshotPath, path, StringComparison.Ordinal);

		if (!moved) {
			return journal;
		}

		CacheJournal there = new(path) { Clock = journal.Clock };
		there.Read();

		return there;
	}
	public string JournalPath => _journal;

	/// <summary>How big the journal is now.</summary>
	public long JournalBytes {
		get {
			lock (_gate) {
				return _journalBytes;
			}
		}
	}

	/// <summary>
	/// The snapshot's text (null when there's none) and the changes since, in order (null JSON: the key is gone). Lines
	/// that can't be read are left out; a journal for another snapshot gives none. Call once, when the cache loads.
	/// </summary>
	public (string? Snapshot, List<(string Key, string? Json)> Changes) Read() {
		lock (_gate) {
			List<(string, string?)> changes = [];
			string? text = null;
			_snapshotId = "";
			_journalOk = false;
			_needsNewline = false;
			_journalBytes = 0;
			_compactedAt = Clock();

			try {
				if (File.Exists(_snapshot)) {
					byte[] bytes = File.ReadAllBytes(_snapshot);
					text = new UTF8Encoding(false).GetString(bytes);
					_snapshotId = Id(bytes);
					_snapshotStamp = Stamp();
				}
			} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				Log.Debug(new Said("couldn't read {0}: {1}", Path.GetFileName(_snapshot), Log.Describe(e)));
			}

			try {
				if (File.Exists(_journal)) {
					byte[] all = File.ReadAllBytes(_journal);
					_journalBytes = all.Length;
					_needsNewline = (all.Length > 0) && (all[^1] != (byte) '\n');
					string[] lines = new UTF8Encoding(false).GetString(all).Split('\n');

					if ((lines.Length > 0) && Header(lines[0]) is { } header && (header.Snapshot == _snapshotId)) {
						_journalOk = true;
						_compactedAt = header.At;
						HeaderLength = Encoding.UTF8.GetByteCount(lines[0]) + 1;

						foreach (string line in lines.Skip(1)) {
							if (Change(line) is { } change) {
								changes.Add(change);
							}
						}
					}
				}
			} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				Log.Debug(new Said("couldn't read {0}: {1}", Path.GetFileName(_journal), Log.Describe(e)));
			}

			return (text, changes);
		}
	}

	/// <summary>What the cache holds now that it has loaded - the same as on disk: what the first save is compared with.</summary>
	public void Loaded(IEnumerable<KeyValuePair<string, string>> entries) {
		lock (_gate) {
			_onDisk = new Dictionary<string, string>(entries, StringComparer.Ordinal);
		}
	}

	/// <summary>
	/// Write down what changed: each entry that differs from what's on disk (and that <paramref name="worth"/> says is worth
	/// it - old JSON, new JSON) as a line on the end of the journal, and each key no longer there as gone. Or, once a day,
	/// with <paramref name="compact"/>, or when the files on disk aren't the ones this wrote: the whole snapshot
	/// (<paramref name="snapshot"/>, expired entries left out) and an empty journal. Returns the bytes written.
	/// </summary>
	public long Save(IReadOnlyDictionary<string, string> entries, Func<string> snapshot, bool compact = false, Func<string, string, string, bool>? worth = null) {
		lock (_gate) {
			bool stranger = File.Exists(_snapshot) ? (Stamp() != _snapshotStamp) : (_snapshotId.Length > 0);
			List<string> added = Lines(entries, worth);

			if (stranger || (compact && ((added.Count > 0) || (_journalOk && (_journalBytes > HeaderLength)))) || ((added.Count > 0) && _journalOk && (Clock() - _compactedAt >= CompactEvery))) {
				return Compact(entries, snapshot);
			}

			// Nothing new: nothing written at all.
			if (added.Count == 0) {
				return 0;
			}

			// No journal of ours yet (the first save after an update, or one left by a stop mid-compaction): one is
			// started over the snapshot as it was read - what is in memory now is that snapshot plus the changes below.
			if (!_journalOk && !StartJournal()) {
				return 0;
			}

			StringBuilder sb = new();

			if (_needsNewline) {
				sb.Append('\n');   // a line cut off by a power cut stays a line of its own, skipped - never glued to this one
			}

			foreach (string line in added) {
				sb.Append(line).Append('\n');
			}

			byte[] bytes = new UTF8Encoding(false).GetBytes(sb.ToString());

			try {
				using (FileStream f = new(_journal, FileMode.Append, FileAccess.Write, FileShare.Read)) {
					f.Write(bytes);
					f.Flush(flushToDisk: true);
				}
			} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				Log.Debug(new Said("couldn't write in {0}: {1}", Path.GetFileName(_journal), Log.Describe(e)));

				return 0;
			}

			_needsNewline = false;
			_journalBytes += bytes.Length;
			DiskWrites.Count(_journal, bytes.Length);
			Apply(entries, worth);

			return bytes.Length;
		}
	}

	/// <summary>Whether the journal holds anything worth compacting on the way out: it has grown past <see cref="BigBytes"/>.</summary>
	public bool Big {
		get {
			lock (_gate) {
				return _journalBytes >= BigBytes;
			}
		}
	}

	/// <summary>Whether the journal holds any change at all.</summary>
	public bool HasChanges {
		get {
			lock (_gate) {
				return _journalOk && (_journalBytes > HeaderLength);
			}
		}
	}

	private long HeaderLength { get; set; }

	private bool StartJournal() {
		string header = HeaderFor(_snapshotId);

		try {
			Folder(_journal);
			AtomicFile.Write(_journal, header);
		} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
			Log.Debug(new Said("couldn't write in {0}: {1}", Path.GetFileName(_journal), Log.Describe(e)));

			return false;
		}

		_journalOk = true;
		_needsNewline = false;
		_compactedAt = Clock();
		_journalBytes = HeaderLength = Encoding.UTF8.GetByteCount(header);

		return true;
	}

	/// <summary>The journal's first line: which snapshot it goes on top of, and when it was started (unix seconds).</summary>
	private string HeaderFor(string snapshotId) =>
		$"{{\"snapshot\":\"{snapshotId}\",\"at\":{new DateTimeOffset(Clock()).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}}}\n";

	private long Compact(IReadOnlyDictionary<string, string> entries, Func<string> snapshot) {
		string text = snapshot();
		byte[] bytes = new UTF8Encoding(false).GetBytes(text);
		string header = HeaderFor(Id(bytes));

		try {
			Folder(_snapshot);

			// The snapshot first, then the journal starts over naming it: stopped between the two, the old journal names the
			// old snapshot and is ignored - everything in it is in the new snapshot already.
			AtomicFile.Write(_snapshot, bytes);
			AtomicFile.Write(_journal, header);
		} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
			Log.Debug(new Said("couldn't write in {0}: {1}", Path.GetFileName(_snapshot), Log.Describe(e)));

			return 0;
		}

		_snapshotId = Id(bytes);
		_snapshotStamp = Stamp();
		_compactedAt = Clock();
		_journalOk = true;
		_needsNewline = false;
		_journalBytes = Encoding.UTF8.GetByteCount(header);
		HeaderLength = _journalBytes;
		_onDisk = new Dictionary<string, string>(entries, StringComparer.Ordinal);

		return bytes.Length + _journalBytes;
	}

	private List<string> Lines(IReadOnlyDictionary<string, string> entries, Func<string, string, string, bool>? worth) {
		List<string> lines = [];

		foreach ((string key, string json) in entries) {
			if (!_onDisk.TryGetValue(key, out string? had)) {
				lines.Add($"{{\"k\":{JsonSerializer.Serialize(key)},\"v\":{json}}}");
			} else if (!string.Equals(had, json, StringComparison.Ordinal) && ((worth == null) || worth(key, had, json))) {
				lines.Add($"{{\"k\":{JsonSerializer.Serialize(key)},\"v\":{json}}}");
			}
		}

		foreach (string key in _onDisk.Keys) {
			if (!entries.ContainsKey(key)) {
				lines.Add($"{{\"k\":{JsonSerializer.Serialize(key)}}}");
			}
		}

		return lines;
	}

	/// <summary>What <see cref="Lines"/> wrote, now on disk.</summary>
	private void Apply(IReadOnlyDictionary<string, string> entries, Func<string, string, string, bool>? worth) {
		foreach ((string key, string json) in entries) {
			if (!_onDisk.TryGetValue(key, out string? had) || (!string.Equals(had, json, StringComparison.Ordinal) && ((worth == null) || worth(key, had, json)))) {
				_onDisk[key] = json;
			}
		}

		foreach (string key in _onDisk.Keys.Where(k => !entries.ContainsKey(k)).ToList()) {
			_onDisk.Remove(key);
		}
	}

	/// <summary>
	/// The file's folder made if it isn't there yet (config/state on a fresh install) - but only inside a config folder that
	/// is: a cache read from a folder since deleted (the checks' temporary ones) must not make it all again.
	/// </summary>
	private static void Folder(string file) {
		string dir = Path.GetDirectoryName(file)!;

		if (!Directory.Exists(dir)) {
			if (!Directory.Exists(Path.GetDirectoryName(dir))) {
				throw new DirectoryNotFoundException($"{Path.GetDirectoryName(dir)} isn't there any more");
			}

			Directory.CreateDirectory(dir);
		}
	}

	private (long, DateTime) Stamp() {
		try {
			FileInfo f = new(_snapshot);

			return f.Exists ? (f.Length, f.LastWriteTimeUtc) : (0, DateTime.MinValue);
		} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
			return (0, DateTime.MinValue);
		}
	}

	private static string Id(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 12));

	private static (string Snapshot, DateTime At)? Header(string line) {
		try {
			using JsonDocument doc = JsonDocument.Parse(line);

			return doc.RootElement.TryGetProperty("snapshot", out JsonElement s) && (s.ValueKind == JsonValueKind.String)
				&& doc.RootElement.TryGetProperty("at", out JsonElement at) && at.TryGetInt64(out long secs)
					? (s.GetString()!, DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime)
					: null;
		} catch (JsonException) {
			return null;
		}
	}

	/// <summary>One line of the journal, or null when it can't be read (cut off, empty).</summary>
	internal static (string Key, string? Json)? Change(string line) {
		if (string.IsNullOrWhiteSpace(line)) {
			return null;
		}

		try {
			using JsonDocument doc = JsonDocument.Parse(line);

			if ((doc.RootElement.ValueKind != JsonValueKind.Object) || !doc.RootElement.TryGetProperty("k", out JsonElement k) || (k.ValueKind != JsonValueKind.String)) {
				return null;
			}

			return (k.GetString()!, doc.RootElement.TryGetProperty("v", out JsonElement v) ? v.GetRawText() : null);
		} catch (JsonException) {
			return null;
		}
	}
}
