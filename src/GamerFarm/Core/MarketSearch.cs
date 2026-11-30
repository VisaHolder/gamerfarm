using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GamerFarm.Core;

/// <summary>
/// The community market's search, since Steam rebuilt the market on 2026-11-23.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>/market/search/render/?norender=1 - the JSON every search here was read from - answers 404 since then.</item>
/// <item>The search page is now /market/search?appid=753&amp;category_item_class=item_class_2&amp;category_Game=app_440
/// &amp;sort=3&amp;dir=1, server-rendered: the results sit in its <c>#valve-ssr-data</c> script, as the React Query cache's
/// <c>["market_search", {appid, filters, ...}]</c> query. That page is 4.5 MB signed out (every game's filter list comes
/// with it), so it is never fetched for a price.</item>
/// <item>Its next pages come from the page's own query: GET /market/actions?q=Search&amp;qp=[{appid, filters, strQuery,
/// sort, direction, start, count}] with "x-valve-request-type: queryAction" - the same answer as the page's, as JSON,
/// a few KB. Signed out it honours count=100 (the old search sent ten whatever was asked).</item>
/// <item>Each result: strHash (the market name), cSellOrders (listings), strMinSellSubtotal (the lowest listing, what a
/// buyer pays - "$0.15" for a card priceoverview also calls $0.15), eCurrency (1 - US dollars - signed out, whatever
/// the country), asset_description (its type, name and market_bucket_group_id).</item>
/// <item>Filters lost their "tag_" and the app id: category_753_Game[]=tag_app_440 is now category_Game=app_440. Sort 3 is
/// price, dir 1 cheapest first.</item>
/// <item>Skins are grouped: "AK-47 Redline" is one result for every wear, named after one of them, with a
/// market_bucket_group_id. Such a result's price isn't any one item's, so it is never used as one.</item>
/// </list>
/// So every search here is written as the new page's address (<see cref="IsSearch"/>), asked through its JSON query
/// (<see cref="ToAction"/>), and the answer is read back into the shape the old search had (<see cref="ToLegacy"/>) -
/// results[] with hash_name, sell_listings, sell_price (US cents), asset_description; total_count, pagesize - which is
/// what everything that reads a search page reads.
/// </remarks>
public static class MarketSearch {
	/// <summary>The new search page: what every search here is written as.</summary>
	public const string Page = "/market/search?";

	/// <summary>The page's own query for its results.</summary>
	public const string Action = "/market/actions?q=Search&qp=";

	/// <summary>The header the page sends with its queries.</summary>
	public const string RequestTypeHeader = "x-valve-request-type";

	/// <summary>The most results one request asks for. Steam sent a hundred, signed out (2026-11-30).</summary>
	public const int PageSize = 100;

	/// <summary>Sort by price (the page's "sort=3"), cheapest first ("dir=1").</summary>
	public const string CheapestFirst = "sort=3&dir=1";

	/// <summary>A search page, old or new - the retired one still counts, so its 404 is a search's (see PriceBook).</summary>
	public static bool IsSearch(string pathAndQuery) =>
		pathAndQuery.StartsWith(Page, StringComparison.Ordinal) || pathAndQuery.StartsWith("/market/search/", StringComparison.Ordinal);

	/// <summary>One of the page's own queries for its results.</summary>
	public static bool IsAction(string pathAndQuery) => pathAndQuery.StartsWith(Action, StringComparison.Ordinal);

	/// <summary>A filter as the new page writes it: category_&lt;name&gt;=&lt;tag&gt;.</summary>
	public static string Filter(string category, string tag) => $"&category_{category}={Uri.EscapeDataString(tag)}";

	/// <summary>Steam's own items (753) of one game: its cards, backgrounds, emoticons and booster.</summary>
	public static string Game(uint app) => Filter("Game", $"app_{app}");

	/// <summary>One kind of Steam item: 2 a trading card, 3 a background, 4 an emoticon, 5 a booster pack.</summary>
	public static string ItemClass(int cls) => Filter("item_class", $"item_class_{cls}");

	/// <summary>A card's border: 0 normal, 1 foil.</summary>
	public static string Border(int border) => Filter("cardborder", $"cardborder_{border}");

	/// <summary>Normal trading cards of every game - the cheapest-sets walk and the level planner's shortlist.</summary>
	public static readonly string NormalCards = $"{Page}appid=753{ItemClass(2)}{Border(0)}";

	/// <summary>
	/// The page's own JSON query for a search page's address - null when it isn't one of the new page's addresses. Only
	/// what the page itself sends is passed on: appid, filters, the words (q), sort and its direction, start and count.
	/// </summary>
	public static string? ToAction(string pathAndQuery) {
		if (!pathAndQuery.StartsWith(Page, StringComparison.Ordinal)) {
			return null;
		}

		uint app = 0;
		string? words = null;
		int? sort = null, dir = null, start = null, count = null;
		Dictionary<string, List<string>> filters = new(StringComparer.Ordinal);

		foreach (string pair in pathAndQuery[Page.Length..].Split('&', StringSplitOptions.RemoveEmptyEntries)) {
			int eq = pair.IndexOf('=');
			string name = Uri.UnescapeDataString((eq < 0 ? pair : pair[..eq]).Replace('+', ' '));
			string value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
			int? number = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;

			switch (name) {
				case "appid":
					_ = uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out app);

					break;
				case "q":
					words = value;

					break;
				case "sort":
					sort = number;

					break;
				case "dir":
					dir = number;

					break;
				case "start":
					start = number;

					break;
				case "count":
					count = number;

					break;
				default:
					if (name.StartsWith("category_", StringComparison.Ordinal) && (name.Length > 9) && (value.Length > 0)) {
						string category = name[9..];

						if (!filters.TryGetValue(category, out List<string>? tags)) {
							filters[category] = tags = [];
						}

						tags.Add(value);
					}

					break;
			}
		}

		if (app == 0) {
			return null;
		}

		JsonObject query = new() { ["appid"] = app };
		JsonObject f = [];

		foreach ((string category, List<string> tags) in filters) {
			f[category] = new JsonArray([.. tags.Select(static t => (JsonNode) JsonValue.Create(t)!)]);
		}

		query["filters"] = f;
		query["accessoryFilters"] = new JsonObject();

		if (!string.IsNullOrWhiteSpace(words)) {
			query["strQuery"] = words;
		}

		if (sort is { } s) {
			query["sort"] = s;
		}

		if (dir is { } d) {
			query["direction"] = d;
		}

		query["start"] = start ?? 0;
		query["count"] = Math.Clamp(count ?? PageSize, 1, PageSize);

		return Action + Uri.EscapeDataString(new JsonArray(query).ToJsonString());
	}

	/// <summary>
	/// A search answer in the old search's shape: the page's query answer ({"data": {...}}), the page itself (its
	/// <c>#valve-ssr-data</c>), or an answer already in the old shape, which is handed back as it is. Null when it is
	/// none of them.
	/// </summary>
	public static string? ToLegacy(string? body) {
		if (string.IsNullOrWhiteSpace(body)) {
			return null;
		}

		if (body.AsSpan().TrimStart().StartsWith("<", StringComparison.Ordinal)) {
			return FromPage(body);
		}

		try {
			using JsonDocument doc = JsonDocument.Parse(body);
			JsonElement root = doc.RootElement;

			if (root.ValueKind != JsonValueKind.Object) {
				return null;
			}

			if (root.TryGetProperty("results", out JsonElement old) && (old.ValueKind == JsonValueKind.Array)) {
				return body;   // already the old shape
			}

			return root.TryGetProperty("data", out JsonElement data) && (data.ValueKind == JsonValueKind.Object) ? Legacy(data) : null;
		} catch (JsonException) {
			return null;
		}
	}

	/// <summary>The search page's first results, from its server-rendered query cache - in the old search's shape.</summary>
	private static string? FromPage(string html) {
		Match script = Regex.Match(html, "<script\\b[^>]*\\bid=\"valve-ssr-data\"[^>]*>(.*?)</script>",
			RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		if (!script.Success) {
			return null;
		}

		try {
			using JsonDocument outer = JsonDocument.Parse(script.Groups[1].Value);

			if ((outer.RootElement.ValueKind != JsonValueKind.Object)
				|| !outer.RootElement.TryGetProperty("renderContext", out JsonElement context) || (context.ValueKind != JsonValueKind.Object)
				|| !context.TryGetProperty("queryData", out JsonElement cache)) {
				return null;
			}

			// The cache is itself JSON, written as a string in the page (as on the Steam Awards page, SaleEvents).
			using JsonDocument? inner = cache.ValueKind == JsonValueKind.String ? JsonDocument.Parse(cache.GetString() ?? "") : null;
			JsonElement root = inner?.RootElement ?? cache;

			if ((root.ValueKind != JsonValueKind.Object) || !root.TryGetProperty("queries", out JsonElement queries) || (queries.ValueKind != JsonValueKind.Array)) {
				return null;
			}

			foreach (JsonElement query in queries.EnumerateArray()) {
				if ((query.ValueKind == JsonValueKind.Object) && query.TryGetProperty("queryKey", out JsonElement key) && (key.ValueKind == JsonValueKind.Array)
					&& (key.GetArrayLength() > 0) && (key[0].ValueKind == JsonValueKind.String) && (key[0].GetString() == "market_search")
					&& query.TryGetProperty("state", out JsonElement state) && (state.ValueKind == JsonValueKind.Object)
					&& state.TryGetProperty("data", out JsonElement data) && (data.ValueKind == JsonValueKind.Object)
					&& data.TryGetProperty("pages", out JsonElement pages) && (pages.ValueKind == JsonValueKind.Array) && (pages.GetArrayLength() > 0)
					&& (pages[0].ValueKind == JsonValueKind.Object)) {
					return Legacy(pages[0]);
				}
			}

			return null;
		} catch (JsonException) {
			return null;
		}
	}

	/// <summary>"The market's search answered in another currency" has been said once.</summary>
	private static int _saidCurrency;

	/// <summary>One page of results ({start, total_count, results[]}) in the old search's shape. Null without a results list.</summary>
	private static string? Legacy(JsonElement page) {
		if (!page.TryGetProperty("results", out JsonElement results) || (results.ValueKind != JsonValueKind.Array)) {
			return null;
		}

		static int Int(JsonElement node, string name) => node.TryGetProperty(name, out JsonElement v) && (v.ValueKind == JsonValueKind.Number) && v.TryGetInt32(out int n) ? n : 0;

		int start = Int(page, "start"), total = Int(page, "total_count"), count = 0;
		JsonArray rows = [];

		foreach (JsonElement r in results.EnumerateArray()) {
			if (r.ValueKind != JsonValueKind.Object) {
				continue;
			}

			count++;
			JsonElement description = r.TryGetProperty("asset_description", out JsonElement d) && (d.ValueKind == JsonValueKind.Object) ? d : default;
			string hash = Text(r, "strHash") ?? (description.ValueKind == JsonValueKind.Object ? Text(description, "market_hash_name") : null) ?? "";
			int listings = Int(r, "cSellOrders");
			int currency = r.TryGetProperty("eCurrency", out JsonElement c) && (c.ValueKind == JsonValueKind.Number) && c.TryGetInt32(out int e) ? e : 1;
			int cents = SparePrices.MoneyCents(Text(r, "strMinSellSubtotal")) ?? 0;

			// A group of items (every wear of a skin) is one result: its price is the cheapest of the group, not this one's.
			bool grouped = (description.ValueKind == JsonValueKind.Object) && !string.IsNullOrEmpty(Text(description, "market_bucket_group_id"));

			// Everything here reads a search page as US dollars - and signed out it always was. Anything else isn't used.
			if (currency != 1) {
				if (Interlocked.Exchange(ref _saidCurrency, 1) == 0) {
					Log.Debug(new Said("the market's search answered in currency {0}, not US dollars - its prices aren't used, items are priced one at a time", currency));
				}

				cents = 0;
			}

			if (grouped || (cents <= 0)) {
				listings = 0;
				cents = 0;
			}

			JsonObject row = new() {
				["name"] = description.ValueKind == JsonValueKind.Object ? Text(description, "name") ?? hash : hash,
				["hash_name"] = hash,
				["sell_listings"] = listings,
				["sell_price"] = cents,
				["sell_price_text"] = Text(r, "strMinSellSubtotal") ?? ""
			};

			if (description.ValueKind == JsonValueKind.Object) {
				row["asset_description"] = JsonNode.Parse(description.GetRawText());
			}

			rows.Add(row);
		}

		// How many a page holds: a full page short of the end says it; the last page doesn't (0 - unknown).
		int pageSize = (count > 0) && (start + count < total) ? count : 0;

		return new JsonObject {
			["success"] = true,
			["start"] = start,
			["pagesize"] = pageSize,
			["total_count"] = total,
			["results"] = rows
		}.ToJsonString();
	}

	private static string? Text(JsonElement node, string name) =>
		node.TryGetProperty(name, out JsonElement v) && (v.ValueKind == JsonValueKind.String) ? v.GetString() : null;
}
