using System.Text.Json;
using GamerFarm.Config;

using GamerFarm.Core;

namespace GamerFarm;

/// <summary>
/// What Steam's public store says about a game, cached to disk so the achievement hunter can choose targets
/// without asking the store the same thing over and over. Store facts effectively never change, so an answer is
/// kept for good once we have it.
///
/// Four things are worth knowing about a candidate:
///   - is it a GAME at all (not DLC, a demo, a soundtrack, a tool or a video),
///   - is it single-player,
///   - does it have achievements, and
///   - do real people play it - the review count, which is how bundle filler is told from a game.
///
/// This is the one place the app touches store.steampowered.com. It's only ever reached when the achievement
/// hunter is on (off by default), and lookups are throttled and fail-safe: a network blip returns "unknown" and is
/// simply retried later, never cached as a false negative.
/// </summary>
public static class GameCatalog {
	/// <summary>Bumped when a new fact is added, so older cached entries are re-fetched instead of trusted.</summary>
	/// <remarks>3: whether the game is online at all (see <see cref="Facts.Online"/>) - a cached entry without it is
	/// asked again, and until then the game counts as not known, so nothing is unlocked in it.</remarks>
	private const int CurrentVersion = 3;

	private sealed class Entry {
		public int V { get; set; }
		public bool Game { get; set; }
		public bool Single { get; set; }
		public bool Achievements { get; set; }
		public int Reviews { get; set; }
		public bool Multi { get; set; }
		public bool AntiCheat { get; set; }
		public bool Service { get; set; }
	}

	/// <summary>Everything the hunter wants to know about one app. Null anywhere means "ask again later".</summary>
	/// <param name="Multi">The store lists any multiplayer or co-op at all (Multi-player, Co-op, PvP, online, LAN, cross-platform).</param>
	/// <param name="AntiCheat">The store lists Valve Anti-Cheat.</param>
	/// <param name="Service">An online service rather than a game you own and play alone: free to play, an MMO, in-app
	/// purchases, or a publisher account it needs (Activision, EA, Ubisoft, Wargaming...).</param>
	public sealed record Facts(bool IsGame, bool Single, bool Achievements, int Reviews, bool Multi = false, bool AntiCheat = false, bool Service = false) {
		/// <summary>Anything about it that is online - where its achievements are another server's business.</summary>
		public bool Online => Multi || AntiCheat || Service;
	}

	/// <summary>
	/// Store categories (by id) that mean a game is played with or against other people somewhere: Multi-player (1),
	/// Co-op (9), MMO (20), Cross-Platform Multiplayer (27), Online PvP (36), Online Co-op (38), LAN PvP (47), LAN Co-op
	/// (48), PvP (49). Local split screen alone (24, 37, 39) is a sofa, not a server, and isn't here.
	/// </summary>
	internal static readonly HashSet<int> MultiCategories = [1, 9, 20, 27, 36, 38, 47, 48, 49];

	/// <summary>Valve Anti-Cheat enabled.</summary>
	internal const int VacCategory = 8;

	/// <summary>In-App Purchases - a live-service shop, and the game's own servers behind it.</summary>
	internal const int InAppCategory = 35;

	/// <summary>Store genres (by id) of an online service: Massively Multiplayer (29), Free To Play (37).</summary>
	internal static readonly HashSet<string> ServiceGenres = ["29", "37"];

	/// <summary>
	/// Reads the facts out of one appdetails "data" object. Categories by id - the description is in whatever language
	/// the store answered in - with the English name as a fallback for an answer without ids.
	/// </summary>
	internal static Facts Read(JsonElement data) {
		bool game = data.TryGetProperty("type", out JsonElement type) && (type.GetString() == "game");
		int reviews = data.TryGetProperty("recommendations", out JsonElement recs)
			&& recs.TryGetProperty("total", out JsonElement total) && total.TryGetInt32(out int n) ? n : 0;
		bool single = false, achievements = false, multi = false, vac = false, service = false;

		if (data.TryGetProperty("categories", out JsonElement cats) && (cats.ValueKind == JsonValueKind.Array)) {
			foreach (JsonElement c in cats.EnumerateArray()) {
				int id = c.TryGetProperty("id", out JsonElement i) && ((i.ValueKind == JsonValueKind.Number && i.TryGetInt32(out int v)) || (i.ValueKind == JsonValueKind.String && int.TryParse(i.GetString(), out v))) ? v : -1;
				string? desc = c.TryGetProperty("description", out JsonElement d) ? d.GetString() : null;

				if ((id == 2) || (desc == "Single-player")) {
					single = true;
				} else if ((id == 22) || (desc == "Steam Achievements")) {
					achievements = true;
				} else if ((id == VacCategory) || (desc == "Valve Anti-Cheat enabled")) {
					vac = true;
				} else if ((id == InAppCategory) || (desc == "In-App Purchases")) {
					service = true;
				} else if (MultiCategories.Contains(id) || desc is "Multi-player" or "Co-op" or "MMO" or "Online PvP" or "Online Co-op" or "PvP" or "Cross-Platform Multiplayer" or "LAN PvP" or "LAN Co-op") {
					multi = true;
				}
			}
		}

		if (data.TryGetProperty("genres", out JsonElement genres) && (genres.ValueKind == JsonValueKind.Array)) {
			foreach (JsonElement g in genres.EnumerateArray()) {
				string? id = g.TryGetProperty("id", out JsonElement i) ? (i.ValueKind == JsonValueKind.String ? i.GetString() : i.ToString()) : null;
				string? desc = g.TryGetProperty("description", out JsonElement d) ? d.GetString() : null;

				if (((id != null) && ServiceGenres.Contains(id)) || desc is "Massively Multiplayer" or "Free To Play" or "Free to Play") {
					service = true;
				}
			}
		}

		if (data.TryGetProperty("is_free", out JsonElement free) && (free.ValueKind == JsonValueKind.True)) {
			service = true;
		}

		// "Activision Account (Supports Linking to Steam Account)", "EA account", "Wargaming.net account": a publisher
		// account the game signs in to - its own servers, its own records, its own anti-cheat.
		if (data.TryGetProperty("ext_user_account_notice", out JsonElement ext) && (ext.ValueKind == JsonValueKind.String) && !string.IsNullOrWhiteSpace(ext.GetString())) {
			service = true;
		}

		return new Facts(game, single, achievements, reviews, multi, vac, service);
	}

	private static readonly Dictionary<uint, Entry> Cache = [];
	private static readonly SemaphoreSlim FileGate = new(1, 1);
	private static readonly HttpClient Http = Browser.Anonymous(TimeSpan.FromSeconds(20));
	private static DateTime _lastCall = DateTime.MinValue;
	private static DateTime _coolUntil = DateTime.MinValue;
	private static DateTime _lastSave = DateTime.MinValue;
	private static bool _loaded;
	private static readonly Lock LoadGate = new();

	private static string Path => System.IO.Path.Combine(ConfigStore.ConfigDir, "state", "gamecatalog.json");

	/// <summary>
	/// True = a game with achievements that people actually play. False = not a target. Null =
	/// couldn't find out (store unreachable / unknown app), so the caller should try again later rather than
	/// treating it as "no". By default only offline single-player games qualify; <paramref name="allowOnline"/>
	/// (grind mode) drops the Single and Online checks while still requiring a real game with achievements and reviews.
	/// </summary>
	public static async Task<bool?> IsHuntableAsync(uint app, int minReviews, CancellationToken ct, bool allowOnline = false) {
		Facts? facts = await LookUpAsync(app, ct).ConfigureAwait(false);

		if (facts == null) {
			return null;
		}

		return facts.IsGame && facts.Achievements && (facts.Reviews >= Math.Max(0, minReviews))
			&& (allowOnline || (facts.Single && !facts.Online));
	}

	/// <summary>
	/// What we already know about one app, without asking the store. Null means "not looked up yet".
	///
	/// For anything that must answer NOW - a command someone typed - because a cold cache would otherwise turn one
	/// question into a several-minute throttled sweep of the whole library.
	/// </summary>
	public static Facts? Known(uint app) {
		Load();

		lock (Cache) {
			return Cache.TryGetValue(app, out Entry? e) && (e.V >= CurrentVersion)
				? Of(e)
				: null;
		}
	}

	/// <summary>Everything known about one app, or null if the store wouldn't say.</summary>
	public static async Task<Facts?> LookUpAsync(uint app, CancellationToken ct) {
		Load();

		lock (Cache) {
			if (Cache.TryGetValue(app, out Entry? cached) && (cached.V >= CurrentVersion)) {
				return Of(cached);
			}
		}

		// One store call at a time, spaced out - the store rate-limits a burst, and the hunter is never in a hurry.
		await FileGate.WaitAsync(ct).ConfigureAwait(false);

		try {
			lock (Cache) {
				if (Cache.TryGetValue(app, out Entry? cached) && (cached.V >= CurrentVersion)) {
					return Of(cached);   // filled in while we waited
				}
			}

			if (DateTime.UtcNow < _coolUntil) {
				return null;   // the store told us to slow down - nothing is learned by asking again yet
			}

			TimeSpan since = DateTime.UtcNow - _lastCall;

			if (since < TimeSpan.FromSeconds(1.5)) {
				await Task.Delay(TimeSpan.FromSeconds(1.5) - since, ct).ConfigureAwait(false);
			}

			_lastCall = DateTime.UtcNow;

			using HttpResponseMessage response = await Http.GetAsync(
				$"https://store.steampowered.com/api/appdetails?appids={app}&filters=basic,categories,genres,recommendations&l=english", ct).ConfigureAwait(false);

			// The store allows roughly two hundred questions every five minutes, and a sweep of a family library
			// runs straight into that. A 429 means every lookup until it lifts is wasted, so stop asking.
			if (!response.IsSuccessStatusCode) {
				_coolUntil = DateTime.UtcNow.AddMinutes(response.StatusCode == System.Net.HttpStatusCode.TooManyRequests ? 10 : 2);
				Log.Debug(new Said("the store answered {0} - pausing game lookups until {1}", (int) response.StatusCode, (_coolUntil.ToLocalTime()).ToString("HH:mm")));

				return null;
			}

			string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
			using JsonDocument doc = JsonDocument.Parse(body);

			if (!doc.RootElement.TryGetProperty(app.ToString(), out JsonElement node) || !node.TryGetProperty("success", out JsonElement ok)) {
				Log.Debug($"store lookup for {app}: no entry or \"success\" for it in the answer from {Log.Where(response.RequestMessage?.RequestUri)}");

				return null;
			}

			Log.Recovered("catalog:lookup");

			// The store's clear "no such app" - delisted, private, a sale or event badge. That's an answer too, and
			// remembering it is what stops the same app being asked about on every sweep.
			if ((ok.ValueKind == JsonValueKind.False) || !node.TryGetProperty("data", out JsonElement data)) {
				Entry none = new() { V = CurrentVersion };

				lock (Cache) {
					Cache[app] = none;
					_dirty = true;
				}

				if (DateTime.UtcNow - _lastSave > TimeSpan.FromSeconds(30)) {
					_lastSave = DateTime.UtcNow;
					await SaveAsync().ConfigureAwait(false);
				}

				return new Facts(false, false, false, 0);
			}

			Facts read = Read(data);
			Entry entry = new() {
				V = CurrentVersion,

				// "game" excludes dlc, demo, music, video, series, hardware and tool. An account playing a
				// soundtrack or a DLC entry is the kind of thing nobody does by accident twice.
				Game = read.IsGame,
				Single = read.Single,
				Achievements = read.Achievements,
				Reviews = read.Reviews,
				Multi = read.Multi,
				AntiCheat = read.AntiCheat,
				Service = read.Service
			};

			lock (Cache) {
				Cache[app] = entry;
				_dirty = true;
			}

			// Written every so often rather than after every lookup: a family library is over a thousand games, and
			// re-serialising the whole catalogue thirteen hundred times to add one line each is pure disk churn.
			// Nothing is lost by waiting - an unsaved entry is simply looked up again next time.
			if (DateTime.UtcNow - _lastSave > TimeSpan.FromSeconds(30)) {
				_lastSave = DateTime.UtcNow;
				await SaveAsync().ConfigureAwait(false);
			}

			return Of(entry);
		} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
			throw;   // only ours - a request timing out is one too, and letting that through stopped the caller's module
		} catch (Exception e) {
			// A sweep asks about hundreds of apps in a row: with the store unreachable, one line - not one per app.
			Log.DebugOnChange("catalog:lookup", $"store lookups failing: {Log.Describe(e)}");

			return null;
		} finally {
			FileGate.Release();
		}
	}

	/// <summary>
	/// One question to the store, in the same queue as the catalogue's own lookups, at least <paramref name="gap"/>
	/// after the last one from either.
	///
	/// The store's limit is about two hundred questions every five minutes for this whole PC, not per caller. Working
	/// out a game's DLC achievements (<see cref="DlcAchievements"/>) can take a hundred of them, and asking those
	/// alongside a library sweep on a separate clock is how both end up shut out for ten minutes - so they share
	/// this one, and a 429 either of them gets pauses both. Status 0 means it wasn't asked (the store is cooling off).
	/// </summary>
	internal static async Task<(int Status, string? Body)> StoreGetAsync(string url, TimeSpan gap, CancellationToken ct) {
		await FileGate.WaitAsync(ct).ConfigureAwait(false);

		try {
			if (DateTime.UtcNow < _coolUntil) {
				return (0, null);
			}

			TimeSpan since = DateTime.UtcNow - _lastCall;
			TimeSpan least = gap > TimeSpan.FromSeconds(1.5) ? gap : TimeSpan.FromSeconds(1.5);

			if (since < least) {
				await Task.Delay(least - since, ct).ConfigureAwait(false);
			}

			_lastCall = DateTime.UtcNow;

			using HttpResponseMessage response = await Http.GetAsync(url, ct).ConfigureAwait(false);

			if (!response.IsSuccessStatusCode) {
				_coolUntil = DateTime.UtcNow.AddMinutes(response.StatusCode == System.Net.HttpStatusCode.TooManyRequests ? 10 : 2);
				Log.DebugOnChange("catalog:store", $"the store answered {(int) response.StatusCode} - pausing store lookups until {_coolUntil.ToLocalTime():HH:mm}");

				return ((int) response.StatusCode, null);
			}

			Log.Recovered("catalog:store");

			return (200, await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
		} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
			throw;
		} catch (Exception e) {
			// A request timing out is an OperationCanceledException too - that one is only a failed ask, and must never
			// reach the caller as "stop".
			Log.DebugOnChange("catalog:store", $"store lookup failed: {Log.Describe(e)}");

			return (0, null);
		} finally {
			FileGate.Release();
		}
	}

	private static Facts Of(Entry e) => new(e.Game, e.Single, e.Achievements, e.Reviews, e.Multi, e.AntiCheat, e.Service);

	/// <summary>For the checks: one app's facts put in the cache as if the store had said them.</summary>
	internal static void PutForTests(uint app, Facts f) {
		Load();

		lock (Cache) {
			Cache[app] = new Entry { V = CurrentVersion, Game = f.IsGame, Single = f.Single, Achievements = f.Achievements, Reviews = f.Reviews, Multi = f.Multi, AntiCheat = f.AntiCheat, Service = f.Service };
		}
	}

	private static void Load() {
		// The check and the read under one lock. Marked loaded first and read after, a second caller in the meantime went
		// on as if it were loaded - two callers at once: the second found it loaded while the file was still being read,
		// and its save could write a near-empty catalogue over the real one.
		lock (LoadGate) {
			if (_loaded) {
				return;
			}

			_loaded = true;

			// 2.1.0: the file as last written whole, then each app looked up since from its journal (see CacheJournal).
			_journal = new CacheJournal(Path);
			DiskWrites.Register("gamecatalog", static final => {
				if (_dirty || final) {
					SaveAsync(final).GetAwaiter().GetResult();
				}
			});

			try {
				(string? text, List<(string Key, string? Json)> changes) = _journal.Read();
				Dictionary<uint, Entry> saved = (text != null ? JsonSerializer.Deserialize<Dictionary<uint, Entry>>(text) : null) ?? [];

				foreach ((string key, string? json) in changes) {
					if (!uint.TryParse(key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out uint app)) {
						continue;
					}

					if (json == null) {
						saved.Remove(app);
					} else if (JsonSerializer.Deserialize<Entry>(json) is { } entry) {
						saved[app] = entry;
					}
				}

				lock (Cache) {
					foreach ((uint app, Entry e) in saved) {
						Cache[app] = e;
					}
				}
			} catch (Exception e) {
				Log.Debug(new Said("couldn't read the game catalog: {0}", Log.Describe(e)));
			}

			_journal.Loaded(Entries());
		}
	}

	private static CacheJournal? _journal;
	private static bool _dirty;

	private static Dictionary<string, string> Entries() {
		lock (Cache) {
			return Cache.ToDictionary(static kv => kv.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), static kv => JsonSerializer.Serialize(kv.Value), StringComparer.Ordinal);
		}
	}

	/// <summary>Write out anything the throttled save hasn't got to yet. Called on the way out.</summary>
	public static void Flush() {
		lock (Cache) {
			if (Cache.Count == 0) {
				return;
			}
		}

		SaveAsync(final: true).GetAwaiter().GetResult();
	}

	/// <summary>
	/// One write of the file at a time, the copy taken inside. The way-out <see cref="Flush"/> saved beside a lookup's own
	/// save, outside <see cref="FileGate"/> (held through a whole store call, too long to wait for on the way out) - and
	/// the older copy could land last.
	/// </summary>
	private static readonly SemaphoreSlim SaveGate = new(1, 1);

	/// <summary>2.1.0: the apps looked up since, added to the journal - the whole catalogue only once a day, or on the way
	/// out when the journal has grown big (<paramref name="final"/>).</summary>
	private static async Task SaveAsync(bool final = false) {
		await SaveGate.WaitAsync().ConfigureAwait(false);

		try {
			if (_journal is not { } journal) {
				return;   // never read: nothing new
			}

			_dirty = false;
			Dictionary<uint, Entry> snapshot;

			lock (Cache) {
				snapshot = new Dictionary<uint, Entry>(Cache);
			}

			_journal = journal = CacheJournal.Follow(journal, Path, out bool moved);
			journal.Save(Entries(), () => JsonSerializer.Serialize(snapshot), compact: (final && journal.Big) || moved);
		} catch (Exception e) {
			Log.Debug(new Said("couldn't save the game catalog: {0}", Log.Describe(e)));
		} finally {
			SaveGate.Release();
		}
	}
}
