namespace GamerFarm.Core;

/// <summary>
/// 2.2.3, "Most valuable cards first" (farm order 6): what one card of a game sells for, so the games whose cards are
/// worth the most farm first. A drop is one card of the set at random, so a game is worth what its cards are on average.
/// </summary>
/// <remarks>
/// Only the app's own market prices: each game's US-dollar shortlist (<see cref="SparePrices"/>), one search page for a
/// whole game's items, which spare items, booster packs and the sell preview read and keep already. Dollars are fine for
/// putting games in order - which is worth more doesn't depend on the currency, the same as a pack decision.
/// <list type="bullet">
/// <item>A shortlist already held is used as it is, however old (up to the fortnight it's kept).</item>
/// <item>A game is looked up at most once a day: not when its shortlist is under a day old, not when it was asked in the
/// last day (answered or not).</item>
/// <item>Lookups go through the price book's own queue (<see cref="PriceBook.MarketGetAsync"/>), the same gap and hourly
/// cap as every market request, as background requests (half the cap at most), <see cref="MaxLookupsARound"/> games a
/// round, one round at a time, and none while the market's pause stands.</item>
/// <item>A game with no known price goes after the priced ones, in the old order.</item>
/// </list>
/// </remarks>
public static class CardValues {
	/// <summary>Games looked up in one round, at most.</summary>
	public const int MaxLookupsARound = 10;

	/// <summary>A shortlist this young is fresh, and a game asked this recently isn't asked again.</summary>
	public static readonly TimeSpan FreshFor = TimeSpan.FromDays(1);

	/// <summary>When each game was last asked about here - answered or not.</summary>
	private static readonly Dictionary<uint, DateTime> Asked = [];

	private static readonly Lock Gate = new();

	/// <summary>1 while a round of lookups is running.</summary>
	private static int _running;

	/// <summary>How one game's shortlist is read from the market. The checks put a pretend one here.</summary>
	internal static Func<uint, CancellationToken, Task<bool>> PriceGame = SparePrices.PriceGameAsync;

	/// <summary>Only the checks: forget what was asked, and put the real market back.</summary>
	internal static void Reset() {
		lock (Gate) {
			Asked.Clear();
		}

		PriceGame = SparePrices.PriceGameAsync;
	}

	/// <summary>
	/// What one normal card of the game sells for, on average, in US cents - from its shortlist as held. Null when there is
	/// no shortlist, or nobody sells any of its cards.
	/// </summary>
	public static int? CentsOf(uint app) {
		if (SparePrices.Cached(app) is not { } g) {
			return null;
		}

		List<int> cards = [.. g.Items.Values.Where(static r => (r.Kind == SpareKind.Card) && (r.Cents > 0)).Select(static r => r.Cents)];

		return cards.Count == 0 ? null : (int) Math.Round(cards.Average(), MidpointRounding.AwayFromZero);
	}

	/// <summary>
	/// The games, the ones whose cards sell for the most first. Games with no known price come after, in the order they
	/// came in (LINQ's sort keeps it), and so do priced games worth the same.
	/// </summary>
	public static IEnumerable<T> Order<T>(IEnumerable<T> games, Func<T, uint> app) {
		List<(T Game, int? Cents)> priced = [.. games.Select(g => (g, CentsOf(app(g))))];

		return priced.OrderByDescending(static p => p.Cents.HasValue).ThenByDescending(static p => p.Cents ?? 0).Select(static p => p.Game);
	}

	/// <summary>Whether a game may be looked up now: its shortlist isn't fresh, and it wasn't asked in the last day.</summary>
	public static bool Due(uint app, DateTime now) {
		if ((SparePrices.Cached(app) is { } g) && (now - g.When < FreshFor)) {
			return false;
		}

		lock (Gate) {
			return !Asked.TryGetValue(app, out DateTime at) || (now - at >= FreshFor);
		}
	}

	/// <summary>
	/// Look the due games up in the background, unless a round is running already. Returns at once; the next time the
	/// queue is put in order uses what came back.
	/// </summary>
	public static void LookUpSoon(IEnumerable<uint> apps, string source) {
		List<uint> due = [.. apps.Distinct().Where(a => Due(a, DateTime.UtcNow)).Take(MaxLookupsARound)];

		if ((due.Count == 0) || (Interlocked.CompareExchange(ref _running, 1, 0) != 0)) {
			return;
		}

		Background.Run("couldn't look up card prices", async () => {
			try {
				await LookUpAsync(due, CancellationToken.None).ConfigureAwait(false);
			} finally {
				Volatile.Write(ref _running, 0);
			}
		}, source);
	}

	/// <summary>
	/// One round: each due game's shortlist from the market, at most <see cref="MaxLookupsARound"/>, through the price
	/// book's queue as background requests. Stops at the market's pause. How many games were asked about.
	/// </summary>
	internal static async Task<int> LookUpAsync(IReadOnlyList<uint> apps, CancellationToken ct) {
		int asked = 0;
		bool before = PriceBook.Background.Value;
		PriceBook.Background.Value = true;   // never what a sale is decided by: it takes the background's share

		try {
			foreach (uint app in apps) {
				if ((asked >= MaxLookupsARound) || (PriceBook.PausedUntil != null) || ct.IsCancellationRequested) {
					break;
				}

				if (!Due(app, DateTime.UtcNow)) {
					continue;
				}

				lock (Gate) {
					Asked[app] = DateTime.UtcNow;
				}

				asked++;
				bool ok = await PriceGame(app, ct).ConfigureAwait(false);
				Log.Debug($"card prices for {GameNames.Of(app)}: {(ok ? CentsOf(app) is int c ? $"{c} US cents a card" : "none on the market" : "the market didn't answer")}");
			}
		} finally {
			PriceBook.Background.Value = before;
		}

		return asked;
	}
}
