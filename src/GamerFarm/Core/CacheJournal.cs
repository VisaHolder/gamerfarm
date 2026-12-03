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
/// 2.1.1: the lines wait in memory and go to the end of the journal together, at most every 5 minutes (see
/// <see cref="DiskWrites"/>), on the way out and before a backup - and without asking the disk to confirm them first. On
/// the home server each little write cost the filesystem its own bookkeeping (about 0.8 GB a day for 21 MB of data), so how
/// many writes there are mattered more than their size. A power cut loses at most the last 5 minutes of prices, which are
/// simply asked for again; a line it cut off is skipped as before.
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

	/// <summary>2.1.1: lines this big waiting are written straight away, not left for the next round.</summary>
	public const int PendingMaxBytes = 256 * 1024;

	/// <summary>2.1.1: lines decided on but not on disk yet - written by <see cref="Write"/>.</summary>
	private readonly StringBuilder _pending = new();
	private int _pendingBytes;

	/// <summary>2.1.1: every journal made, for <see cref="WriteAll"/> - weakly, so one a check made and dropped can go.</summary>
	private static readonly List<WeakReference<CacheJournal>> Made = [];
	private static readonly Lock MadeGate = new();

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

		lock (MadeGate) {
			Made.RemoveAll(static w => !w.TryGetTarget(out _));
			Made.Add(new WeakReference<CacheJournal>(this));
		}
	}

	/// <summary>2.1.1: every journal's waiting lines written now - the 5-minute round, the way out, before a backup.</summary>
	public static void WriteAll() {
		List<CacheJournal> all = [];

		lock (MadeGate) {
			foreach (WeakReference<CacheJournal> w in Made) {
				if (w.TryGetTarget(out CacheJournal? j)) {
					all.Add(j);
				}
			}
		}

		foreach (CacheJournal j in all) {
			j.Write();
		}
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

		journal.Drop();   // what it held goes whole into the new place - not into the old folder's journal as well
		CacheJournal there = new(path) { Clock = journal.Clock };
		there.Read();

		return there;
	}
	public string JournalPath => _journal;

	/// <summary>How big the journal is now, the lines still waiting counted in.</summary>
	public long JournalBytes {
		get {
			lock (_gate) {
				return _journalBytes + _pendingBytes;
			}
		}
	}

	/// <summary>2.1.1: whether lines are waiting to be written.</summary>
	public bool Pending {
		get {
			lock (_gate) {
				return _pendingBytes > 0;
			}
		}
	}

	/// <summary>2.1.1: the waiting lines forgotten - the folder moved, or a restore put other files in place.</summary>
	private void Drop() {
		lock (_gate) {
			_pending.Clear();
			_pendingBytes = 0;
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
			_pending.Clear();   // 2.1.1: read again (a restore): what was waiting belongs to the files replaced
			_pendingBytes = 0;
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
	/// (<paramref name="snapshot"/>, expired entries left out) and an empty journal. Returns the bytes written or set to wait.
	/// 2.1.1: the lines wait in memory for <see cref="Write"/> (at most 5 minutes, see <see cref="DiskWrites"/>) - unless
	/// <see cref="PendingMaxBytes"/> of them are waiting.
	/// </summary>
	public long Save(IReadOnlyDictionary<string, string> entries, Func<string> snapshot, bool compact = false, Func<string, string, string, bool>? worth = null) {
		lock (_gate) {
			bool stranger = File.Exists(_snapshot) ? (Stamp() != _snapshotStamp) : (_snapshotId.Length > 0);
			List<string> added = Lines(entries, worth);

			if (stranger || (compact && ((added.Count > 0) || (_pendingBytes > 0) || (_journalOk && (_journalBytes > HeaderLength)))) || ((added.Count > 0) && _journalOk && (Clock() - _compactedAt >= CompactEvery))) {
				return Compact(entries, snapshot);
			}

			// Nothing new: nothing written at all.
			if (added.Count == 0) {
				return 0;
			}

			int before = _pendingBytes;

			foreach (string line in added) {
				_pending.Append(line).Append('\n');
				_pendingBytes += Encoding.UTF8.GetByteCount(line) + 1;
			}

			// Counted as on disk from now: the next save adds only what changes after this.
			Apply(entries, worth);

			if (_pendingBytes >= PendingMaxBytes) {
				WriteLocked();
			}

			return _pendingBytes > 0 ? _pendingBytes - before : 0;
		}
	}

	/// <summary>
	/// 2.1.1: the waiting lines added to the end of the journal, in one write, not synced to the disk (losing them to a power
	/// cut is harmless - see the class). Returns the bytes written. Lines that couldn't be written wait for the next time.
	/// </summary>
	public long Write() {
		lock (_gate) {
			return WriteLocked();
		}
	}

	private long WriteLocked() {
		if (_pendingBytes == 0) {
			return 0;
		}

		// No journal of ours yet (the first save after an update, or one left by a stop mid-compaction): one is started over
		// the snapshot as it was read - what is in memory now is that snapshot plus the changes waiting.
		if (!_journalOk && !StartJournal()) {
			return 0;
		}

		string text = (_needsNewline ? "\n" : "") + _pending;   // a line cut off by a power cut stays a line of its own, skipped
		byte[] bytes = new UTF8Encoding(false).GetBytes(text);

		try {
			using FileStream f = new(_journal, FileMode.Append, FileAccess.Write, FileShare.Read);
			f.Write(bytes);
		} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
			Log.Debug(new Said("couldn't write in {0}: {1}", Path.GetFileName(_journal), Log.Describe(e)));

			return 0;
		}

		_needsNewline = false;
		_journalBytes += bytes.Length;
		_pending.Clear();
		_pendingBytes = 0;
		DiskWrites.Count(_journal, bytes.Length);

		return bytes.Length;
	}

	/// <summary>Whether the journal holds anything worth compacting on the way out: it has grown past <see cref="BigBytes"/>
	/// (the lines waiting counted in).</summary>
	public bool Big {
		get {
			lock (_gate) {
				return _journalBytes + _pendingBytes >= BigBytes;
			}
		}
	}

	/// <summary>Whether the journal holds any change at all, or has some waiting.</summary>
	public bool HasChanges {
		get {
			lock (_gate) {
				return (_pendingBytes > 0) || (_journalOk && (_journalBytes > HeaderLength));
			}
		}
	}

	private long HeaderLength { get; set; }

	private bool StartJournal() {
		string header = HeaderFor(_snapshotId);

		try {
			Folder(_journal);
			WriteHeader(header);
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

	/// <summary>
	/// 2.1.1: the journal started over with its first line - written in place, not as a new copy synced and renamed. Cut
	/// off by a power cut, it names no snapshot and is ignored: the snapshot on disk already holds everything (it is written,
	/// whole and synced, before this), or the lines lost are prices simply asked for again.
	/// </summary>
	private void WriteHeader(string header) {
		byte[] bytes = new UTF8Encoding(false).GetBytes(header);

		using (FileStream f = new(_journal, FileMode.Create, FileAccess.Write, FileShare.Read)) {
			f.Write(bytes);
		}

		DiskWrites.Count(_journal, bytes.Length);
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
			WriteHeader(header);
		} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
			Log.Debug(new Said("couldn't write in {0}: {1}", Path.GetFileName(_snapshot), Log.Describe(e)));

			return 0;
		}

		_snapshotId = Id(bytes);
		_snapshotStamp = Stamp();
		_compactedAt = Clock();
		_pending.Clear();   // 2.1.1: everything waiting is in the snapshot just written
		_pendingBytes = 0;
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
