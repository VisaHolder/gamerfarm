using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GamerFarm.Config;

namespace GamerFarm.Core;

/// <summary>
/// 2.1.4: 'market raw &lt;account&gt; listings|history|orders|billing|fees|order:&lt;id&gt;' - one read-only GET of one of the rebuilt market's own
/// queries, its answer written to a file in the logs folder with everything about the person masked, so a real signed-in
/// answer can be looked at (and made into a test sample) without the account's data in it. Nothing is sent, changed or
/// bought; the reply is only the file and its size.
/// </summary>
public static partial class MarketRaw {
	/// <summary>What can be asked, and the address each one is (the first page, as the app itself asks it).</summary>
	public static readonly IReadOnlyDictionary<string, Func<Uri>> Queries = new Dictionary<string, Func<Uri>>(StringComparer.OrdinalIgnoreCase) {
		["listings"] = static () => Seller.ListingsUri("active", 0),
		["history"] = static () => Seller.HistoryUri(0),
		["orders"] = static () => SteamCardMarket.BuyOrdersQuery(0),
		["billing"] = static () => SteamCardMarket.BillingQuery,
		["fees"] = static () => new Uri(WebSession.Community, $"/market/actions?q=QueryFeeStructure&qp={Uri.EscapeDataString("[753,1]")}")
	};

	/// <summary>2.2.2: 'order:&lt;id&gt;' - one buy order's status. Null when it isn't that.</summary>
	private static Uri? OrderQuery(string what) =>
		what.StartsWith("order:", StringComparison.OrdinalIgnoreCase) && (what.Length is > 6 and <= 26) && what[6..].All(char.IsAsciiDigit) ? SteamCardMarket.StatusQuery(what[6..]) : null;

	/// <summary>Whether this can be asked.</summary>
	public static bool Knows(string what) => Queries.ContainsKey(what) || (OrderQuery(what) != null);

	/// <summary>What a masked value is written as.</summary>
	public const string Hidden = "[masked]";

	/// <summary>
	/// Names whose value is about the person, their money or their sign-in - masked whole, whatever it holds (an object, a
	/// list, a number). Matched in lower case, anywhere in the name: "steamid_actor", "ulSteamID", "billing_address",
	/// "localized_country", "wallet_balance", "strPersonaName".
	/// </summary>
	private static readonly string[] PersonalNames = [
		"steamid", "accountid", "account_name", "accountname", "persona", "nickname", "avatar", "vanity", "profile", "partner", "actor",
		"country", "address", "city", "postcode", "postal", "zip", "firstname", "lastname", "first_name", "last_name", "fullname", "full_name",
		"phone", "email", "balance", "billing", "token", "secret", "password", "session", "cookie", "auth", "login", "ipaddress", "ip_address"
	];

	/// <summary>Names masked only as they are, not inside longer ones: "state" (a province) is personal, "eListingState" isn't.</summary>
	private static readonly HashSet<string> PersonalExact = new(StringComparer.OrdinalIgnoreCase) { "state", "states", "name_on_card", "ip", "username", "user" };

	/// <summary>A wallet's amounts and limits - every wallet_* but its currency, which the answers are read in.</summary>
	private static bool IsWalletAmount(string lower) => lower.StartsWith("wallet_", StringComparison.Ordinal) && (lower != "wallet_currency");

	public static bool MaskedName(string name) {
		string lower = name.ToLowerInvariant();

		return PersonalExact.Contains(lower) || IsWalletAmount(lower) || PersonalNames.Any(p => lower.Contains(p, StringComparison.Ordinal));
	}

	/// <summary>A SteamID64 (an individual account's), wherever it is in a text or as a number.</summary>
	[GeneratedRegex(@"7656119\d{10}")]
	private static partial Regex SteamId64();

	/// <summary>A profile address: steamcommunity.com/id/&lt;vanity&gt; or /profiles/&lt;id&gt;.</summary>
	[GeneratedRegex(@"(?i)(/(?:id|profiles)/)[^/\s""?#]+")]
	private static partial Regex ProfileUrl();

	/// <summary>Anything that looks like a key or a token: 24 or more letters, digits and _-+/= with both letters and digits in it.</summary>
	[GeneratedRegex(@"(?<![A-Za-z0-9_\-+/=])(?=[A-Za-z0-9_\-+/=]*[A-Za-z])(?=[A-Za-z0-9_\-+/=]*\d)[A-Za-z0-9_\-+/=]{24,}")]
	private static partial Regex TokenLike();

	/// <summary>A text with SteamIDs, profile addresses, tokens and keys masked (and whatever <see cref="Log.Scrub"/> hides).</summary>
	public static string MaskText(string text) {
		string s = Log.Scrub(text);
		s = SteamId64().Replace(s, Hidden);
		s = ProfileUrl().Replace(s, "$1" + Hidden);

		return TokenLike().Replace(s, Hidden);
	}

	/// <summary>
	/// A JSON answer with every personal value masked: by name (<see cref="MaskedName"/>), and in every other text and
	/// number - a SteamID64, a profile address, anything token-like. Null when it isn't JSON (then nothing of it is kept).
	/// </summary>
	public static string? Mask(string json) {
		JsonNode? node;

		try {
			node = JsonNode.Parse(json);
		} catch (JsonException) {
			return null;
		}

		return Walk(node)?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "null";
	}

	private static JsonNode? Walk(JsonNode? node) {
		switch (node) {
			case JsonObject o:
				foreach (string key in o.Select(static p => p.Key).ToList()) {
					o[key] = MaskedName(key) ? (o[key] == null ? null : JsonValue.Create(Hidden)) : Walk(o[key]?.DeepClone());
				}

				return o;
			case JsonArray a:
				for (int i = 0; i < a.Count; i++) {
					a[i] = Walk(a[i]?.DeepClone());
				}

				return a;
			case JsonValue v when v.GetValueKind() == JsonValueKind.String:
				string text = v.GetValue<string>();
				string masked = MaskText(text);

				return masked == text ? v : JsonValue.Create(masked);
			case JsonValue v when v.GetValueKind() == JsonValueKind.Number:
				string number = v.ToJsonString();

				return SteamId64().IsMatch(number) ? JsonValue.Create(Hidden) : v;
			default:
				return node;
		}
	}

	/// <summary>The folder the file goes in: the log files' own, or the logs folder they'd be in.</summary>
	public static string Folder => Log.Folder ?? Path.Combine(ConfigStore.Root, "logs");

	/// <summary>
	/// The file for one answer: the query, when, the HTTP status and the answer masked - or, when it isn't JSON, only that
	/// and its length.
	/// </summary>
	public static string Render(string what, Uri asked, int status, string? body) {
		string? masked = body == null ? null : Mask(body);
		StringBuilder sb = new();
		sb.Append("{\n");
		sb.Append(CultureInfo.InvariantCulture, $"  \"what\": {JsonSerializer.Serialize(what)},\n");
		sb.Append(CultureInfo.InvariantCulture, $"  \"query\": {JsonSerializer.Serialize(Uri.UnescapeDataString(asked.PathAndQuery))},\n");
		sb.Append(CultureInfo.InvariantCulture, $"  \"saved\": {JsonSerializer.Serialize(DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture))},\n");
		sb.Append(CultureInfo.InvariantCulture, $"  \"status\": {status},\n");
		sb.Append(CultureInfo.InvariantCulture, $"  \"note\": {JsonSerializer.Serialize(body == null ? "no answer body" : masked == null ? $"not JSON ({body.Length} characters) - not kept" : "masked: SteamIDs, names, addresses, country, wallet amounts, billing and anything token-like")},\n");
		sb.Append("  \"answer\": ").Append(masked == null ? "null" : masked.Replace("\n", "\n  ", StringComparison.Ordinal)).Append('\n');
		sb.Append("}\n");

		return sb.ToString();
	}

	/// <summary>
	/// Ask once and write the file. Returns the path and its size in bytes, or why not.
	/// </summary>
	/// <param name="folder">Where the file goes - <see cref="Folder"/> unless a test names another.</param>
	public static async Task<(string? Path, long Size, string? Why)> SaveAsync(Bot bot, string what, CancellationToken ct, string? folder = null) {
		if ((OrderQuery(what) ?? (Queries.TryGetValue(what, out Func<Uri>? address) ? address() : null)) is not { } url) {
			return (null, 0, $"'{what}' isn't one of: {string.Join(", ", Queries.Keys)}, order:<id>");
		}

		what = what.Split(':')[0];
		(string? body, System.Net.HttpStatusCode status) = await bot.Web.GetWithStatusAsync(url, ct).ConfigureAwait(false);
		string text = Render(what.ToLowerInvariant(), url, (int) status, body);

		folder ??= Folder;
		Directory.CreateDirectory(folder);
		string safeName = string.Concat(bot.Name.Select(static c => char.IsAsciiLetterOrDigit(c) || (c is '-' or '_') ? c : '_'));
		string path = System.IO.Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"market-raw-{safeName}-{what.ToLowerInvariant()}-{DateTime.Now:yyyyMMdd-HHmmss}.json"));
		await File.WriteAllTextAsync(path, text, ct).ConfigureAwait(false);

		return (path, new FileInfo(path).Length, null);
	}
}
