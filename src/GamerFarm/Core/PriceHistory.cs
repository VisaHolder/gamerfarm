using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GamerFarm.Core;

/// <summary>2.3.0: one point of an item's sale history: the hour (or day) it stands for, the median price then in the wallet's hundredths, and how many sold.</summary>
public sealed record PricePoint(DateTime At, long Cents, int Volume);

/// <summary>
/// 2.3.0: an item's sale history in the wallet's own currency, from Steam's signed-in /market/pricehistory/ - what it
/// really sold for over the last week and month, so one day's dip or spike isn't taken for its price.
/// </summary>
/// <param name="Read">When it was read - the week and the month are counted back from then.</param>
public sealed record PriceHistory(string Hash, int Currency, IReadOnlyList<PricePoint> Points, DateTime Read) {
	/// <summary>
	/// The volume-weighted median price of the last <paramref name="days"/>: the price half of the copies sold went for
	/// at or under. Null when nothing sold in that time.
	/// </summary>
	public long? Median(int days, DateTime? now = null) {
		DateTime to = now ?? Read, from = to.AddDays(-days);
		List<PricePoint> inside = [.. Points.Where(p => (p.At > from) && (p.At <= to.AddHours(1)) && (p.Volume > 0) && (p.Cents > 0)).OrderBy(static p => p.Cents)];
		long total = inside.Sum(static p => (long) p.Volume);

		if (total <= 0) {
			return null;
		}

		long seen = 0;

		foreach (PricePoint p in inside) {
			seen += p.Volume;

			if (seen * 2 >= total) {
				return p.Cents;
			}
		}

		return inside[^1].Cents;
	}

	/// <summary>How many copies sold in the last <paramref name="days"/>.</summary>
	public long Volume(int days, DateTime? now = null) {
		DateTime to = now ?? Read, from = to.AddDays(-days);

		return Points.Where(p => (p.At > from) && (p.At <= to.AddHours(1)) && (p.Volume > 0)).Sum(static p => (long) p.Volume);
	}

	/// <summary>
	/// About how many sell a day over the last <paramref name="days"/> - over the days the history covers when it's
	/// younger than that (a new item), never less than one day.
	/// </summary>
	public double DailyVolume(int days, DateTime? now = null) {
		DateTime to = now ?? Read;
		DateTime first = Points.Count == 0 ? to : Points.Min(static p => p.At);
		double span = Math.Clamp((to - first).TotalDays, 1, days);

		return Volume(days, now) / span;
	}

	/// <summary>The last 7 days' volume-weighted median. Null when nothing sold.</summary>
	public long? Week => Median(7);

	/// <summary>The last 30 days' volume-weighted median. Null when nothing sold.</summary>
	public long? Month => Median(30);

	/// <summary>Whether the last <paramref name="days"/> had enough sales (<see cref="PriceHistories.MinSales"/>) for its median to decide anything.</summary>
	public bool Enough(int days) => Volume(days) >= PriceHistories.MinSales;
}

/// <summary>
/// 2.3.0: reading <see cref="PriceHistory"/> - parsed defensively, kept a few hours an item, and the two rules that use it:
/// selling never far under the week's price (<see cref="Floor"/>), buying never at a spike over the month's (<see cref="Spike"/>).
/// </summary>
public static class PriceHistories {
	/// <summary>Sales a week (or a month) needs before its median decides anything - fewer, and one odd sale could.</summary>
	public const int MinSales = 5;

	/// <summary>How long an item's history is used again before it's read afresh.</summary>
	public static readonly TimeSpan KeepFor = TimeSpan.FromHours(4);

	/// <summary>How long an item whose history couldn't be read (no answer, 429, 500, an odd answer) waits before it's asked again.</summary>
	public static readonly TimeSpan FailedFor = TimeSpan.FromMinutes(30);

	/// <summary>A history whose newest median is this many times over or under today's price is taken for another currency's.</summary>
	public const int Implausible = 20;

	private static readonly ConcurrentDictionary<string, (PriceHistory? History, DateTime At)> Kept = new(StringComparer.Ordinal);

	private static string Key(string hash, int currency) => $"{currency}|{hash}";

	/// <summary>The address of an item's history (Steam's own items, 753).</summary>
	public static Uri Url(string hash) => new(WebSession.Community, $"/market/pricehistory/?appid=753&market_hash_name={Uri.EscapeDataString(hash)}");

	/// <summary>Only the checks: forget every history held.</summary>
	public static void Reset() => Kept.Clear();

	/// <summary>The history held for an item while it's under <see cref="KeepFor"/> old. Null when there's none, or the last read failed.</summary>
	public static PriceHistory? Of(string hash, int currency, DateTime now) =>
		Kept.TryGetValue(Key(hash, currency), out var k) && (k.History != null) && (now - k.At < KeepFor) ? k.History : null;

	/// <summary>
	/// An item's history in <paramref name="currency"/>: the one held when it's fresh, otherwise read through
	/// <paramref name="get"/> (the account's own signed-in session, paced as the market's other reads are) and kept. Null
	/// when it couldn't be read or isn't in that currency - asked again only after <see cref="FailedFor"/>. Never throws for
	/// a bad answer.
	/// </summary>
	public static async Task<PriceHistory?> GetAsync(string hash, int currency, Func<Uri, CancellationToken, Task<string?>> get, DateTime now, CancellationToken ct) {
		if ((currency <= 0) || string.IsNullOrEmpty(hash)) {
			return null;
		}

		string key = Key(hash, currency);

		if (Kept.TryGetValue(key, out var k) && (now - k.At < (k.History == null ? FailedFor : KeepFor))) {
			return k.History;
		}

		string? json;

		try {
			json = await get(Url(hash), ct).ConfigureAwait(false);
		} catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) {
			json = null;
		}

		PriceHistory? read = Parse(json, hash, currency, now);
		Keep(key, read, now);

		return read;
	}

	/// <summary>The most items whose history is held at once - the oldest go first past it.</summary>
	public const int MaxKept = 500;

	/// <summary>How many items' histories are held now (the checks).</summary>
	public static int KeptCount => Kept.Count;

	/// <summary>One item's history (or failed read) kept - and, as it's written, every one past its time dropped, and the oldest past <see cref="MaxKept"/>.</summary>
	internal static void Keep(string key, PriceHistory? read, DateTime now) {
		Kept[key] = (read, now);

		foreach (var gone in Kept.Where(k => now - k.Value.At >= (k.Value.History == null ? FailedFor : KeepFor)).ToList()) {
			Kept.TryRemove(gone);
		}

		if (Kept.Count > MaxKept) {
			foreach (var old in Kept.OrderBy(static k => k.Value.At).Take(Kept.Count - MaxKept).ToList()) {
				Kept.TryRemove(old);
			}
		}
	}

	/// <summary>Points older than this are left out when an answer is read: a month's median needs no more, and Steam sends years.</summary>
	public static readonly TimeSpan PointsFor = TimeSpan.FromDays(31);

	private static readonly Regex DateRx = new(@"^\s*([A-Za-z]{3})[a-z]*\.?\s+(\d{1,2}),?\s+(\d{4})(?:\s+(\d{1,2}))?(?::\s*([+-]?\d{1,2}))?", RegexOptions.CultureInvariant);

	private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

	/// <summary>
	/// One of Steam's history dates - "Dec 01 2026 01: +0" (the hour, then the offset from UTC) - in UTC. "Dec 1 2026",
	/// "December 01 2026 13: -5" and an ISO date read too. Null when it can't be read for certain.
	/// </summary>
	public static DateTime? ParseDate(string? text) {
		if (string.IsNullOrWhiteSpace(text)) {
			return null;
		}

		Match m = DateRx.Match(text);

		if (m.Success) {
			int month = Array.IndexOf(Months, m.Groups[1].Value.ToLowerInvariant()) + 1;
			int day = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), year = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
			int hour = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
			int offset = m.Groups[5].Success && int.TryParse(m.Groups[5].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int o) ? o : 0;

			if ((month <= 0) || (day is < 1 or > 31) || (year is < 2000 or > 2100) || (hour is < 0 or > 23) || (offset is < -14 or > 14) || (day > DateTime.DaysInMonth(year, month))) {
				return null;
			}

			return new DateTime(year, month, day, hour, 0, 0, DateTimeKind.Utc).AddHours(-offset);
		}

		return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime iso) && (iso.Year is >= 2000 and <= 2100)
			? DateTime.SpecifyKind(iso, DateTimeKind.Utc) : null;
	}

	/// <summary>
	/// What each wallet currency's prices start or end with on the market, for the ones that can be told apart. Unknown
	/// currencies are taken on trust; a known one written differently is another currency's history.
	/// </summary>
	/// <remarks>
	/// Numbered as Steam numbers them (WalletRate.UsdRate): 1 USD, 2 GBP, 3 EUR, 4 CHF, 5 RUB, 6 PLN, 7 BRL, 8 JPY, 17 TRY,
	/// 18 UAH, 19 MXN, 20 CAD, 21 AUD, 22 NZD, 23 CNY, 24 INR, 37 KZT. Any one of a currency's signs will do - roubles are
	/// written "pуб." (a Latin p) and "руб.", so they go by "уб" or "₽". The rest aren't checked.
	/// </remarks>
	private static readonly Dictionary<int, string[]> Signs = new() {
		[1] = ["$"], [2] = ["£"], [3] = ["€"], [4] = ["CHF"], [5] = ["уб", "₽"], [6] = ["zł"], [7] = ["R$"], [8] = ["¥"], [17] = ["₺", "TL"], [18] = ["₴"],
		[19] = ["Mex$"], [20] = ["CDN$"], [21] = ["A$"], [22] = ["NZ$"], [23] = ["¥"], [24] = ["₹"], [37] = ["₸"]
	};

	/// <summary>
	/// Whether a history's price_prefix and price_suffix fit the wallet's currency. Neither given, or a currency not in the
	/// table: true (taken on trust - <see cref="Implausible"/> still guards). US dollars only as a bare "$", never "CDN$".
	/// </summary>
	public static bool SignFits(string prefix, string suffix, int currency) {
		string sign = (prefix + " " + suffix).Trim();

		if ((sign.Length == 0) || !Signs.TryGetValue(currency, out string[]? want)) {
			return true;
		}

		if (want is ["$"]) {
			return sign is "$" or "USD" or "US$";
		}

		return want.Any(w => sign.Contains(w, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// A pricehistory answer: {"success":true,"price_prefix":"CDN$ ","price_suffix":"","prices":[["Dec 01 2026 01: +0",0.123,"45"],...]}
	/// - each point's date, the median sale price in whole units of the wallet's money (0.123 is 12.3 cents, rounded) and
	/// how many sold, as text ("1,234") or a number. A point that can't be read is left out. Null when it isn't such an
	/// answer, success is false, it's in another currency, or no point could be read: no history, never a guess.
	/// </summary>
	public static PriceHistory? Parse(string? json, string hash, int currency, DateTime now) {
		if (string.IsNullOrWhiteSpace(json) || !json.TrimStart().StartsWith('{')) {
			return null;
		}

		try {
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;

			if ((root.ValueKind != JsonValueKind.Object) || !root.TryGetProperty("success", out JsonElement ok)
				|| !((ok.ValueKind == JsonValueKind.True) || ((ok.ValueKind == JsonValueKind.Number) && ok.TryGetInt32(out int one) && (one == 1)))) {
				return null;
			}

			string Text(string name) => root.TryGetProperty(name, out JsonElement e) && (e.ValueKind == JsonValueKind.String) ? e.GetString() ?? "" : "";

			if (!SignFits(Text("price_prefix"), Text("price_suffix"), currency)) {
				return null;
			}

			if (!root.TryGetProperty("prices", out JsonElement prices) || (prices.ValueKind != JsonValueKind.Array)) {
				return null;
			}

			List<PricePoint> points = [];

			foreach (JsonElement row in prices.EnumerateArray()) {
				if ((row.ValueKind != JsonValueKind.Array) || (row.GetArrayLength() < 3)) {
					continue;
				}

				JsonElement d = row[0], p = row[1], v = row[2];

				if ((d.ValueKind != JsonValueKind.String) || (ParseDate(d.GetString()) is not DateTime at) || (at > now.AddDays(2)) || (now - at > PointsFor)) {
					continue;
				}

				decimal? price = p.ValueKind switch {
					JsonValueKind.Number when p.TryGetDecimal(out decimal n) => n,
					JsonValueKind.String when decimal.TryParse(p.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal n) => n,
					_ => null
				};

				string count = v.ValueKind switch {
					JsonValueKind.String => new([.. (v.GetString() ?? "").Where(char.IsAsciiDigit)]),
					JsonValueKind.Number => v.TryGetInt64(out long n) ? n.ToString(CultureInfo.InvariantCulture) : "",
					_ => ""
				};

				if ((price is not decimal money) || (money <= 0) || (money > 1_000_000) || !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out int volume) || (volume < 0)) {
					continue;
				}

				long cents = (long) Math.Round(money * 100, MidpointRounding.AwayFromZero);

				if (cents > 0) {
					points.Add(new PricePoint(at, cents, volume));
				}
			}

			return points.Count == 0 ? null : new PriceHistory(hash, currency, [.. points.OrderBy(static x => x.At)], now);
		} catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) {
			return null;
		}
	}

	/// <summary>Whether a history's median is so far from today's price (<paramref name="today"/>) that it must be another currency's.</summary>
	public static bool Plausible(long median, long today) =>
		(median > 0) && (today > 0) && (median <= today * Implausible) && (today <= median * Implausible);

	/// <summary>
	/// Selling: the least a buyer should pay for one, by the week's price - <paramref name="floorPct"/> percent of the last 7
	/// days' volume-weighted median, so one day's dip isn't followed down. 0 when there's no rule: no history, too few sales
	/// in the week, no floor, or a median that can't be this currency's (<see cref="Plausible"/> against <paramref name="today"/>).
	/// </summary>
	public static int Floor(PriceHistory? history, int floorPct, long today) {
		if ((history == null) || (floorPct <= 0) || !history.Enough(7) || (history.Week is not long week) || ((today > 0) && !Plausible(week, today))) {
			return 0;
		}

		return (int) Math.Min(int.MaxValue, (long) Math.Ceiling(week * Math.Clamp(floorPct, 1, 100) / 100m));
	}

	/// <summary>
	/// Buying: whether <paramref name="lowest"/> is a spike - more than <paramref name="spikePct"/> percent over the last 30
	/// days' volume-weighted median. False when it can't tell (no history, too few sales in the month, the rule off) - the
	/// price limits still hold then. A price 20 times or more over the month is a spike too, whatever the currency looks like.
	/// </summary>
	public static bool Spike(PriceHistory? history, long lowest, int spikePct) {
		if ((history == null) || (spikePct <= 0) || (lowest <= 0) || !history.Enough(30) || (history.Month is not long month) || (month <= 0)) {
			return false;
		}

		return lowest * 100 > month * (100L + spikePct);
	}
}
