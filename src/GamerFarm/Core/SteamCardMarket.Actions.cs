using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GamerFarm.Core;

/// <summary>
/// 2.2.2: buy orders through the rebuilt market's own actions - CreateBuyOrder, CancelBuyOrder and QueryBuyOrderStatus, as its
/// page's script sends them (December 2026) - with the addresses from before it (/market/createbuyorder/ and the rest) behind
/// them.
/// </summary>
/// <remarks>
/// Money first: an order goes to the old address only when the new one plainly did nothing with it (<see cref="DidNothing"/>).
/// No answer, a timeout, a rate limit or a server error may have bought - that is unsure, and never sent a second time.
/// </remarks>
public sealed partial class SteamCardMarket {
	internal const string CreateAction = "CreateBuyOrder", CancelAction = "CancelBuyOrder", StatusAction = "QueryBuyOrderStatus";

	/// <summary>2.3.0: Steam's eResult 25 on a new buy order, in words - over its limit for open buy orders (about 10 times the wallet).</summary>
	public const string OverOrderLimit = "over Steam's limit for open buy orders";

	/// <summary>
	/// CreateBuyOrder's body: one card at the order's price, the tax on the fee, the billing details saved on the account (left
	/// out when there are none, as the page does) and, sent again after a confirmation, its id. Never logged: it's personal.
	/// </summary>
	internal static string CreateBody(Modules.BuyOrder order, string confirmation) {
		using MemoryStream stream = new();

		using (Utf8JsonWriter w = new(stream)) {
			w.WriteStartObject();
			w.WriteString("m", CreateAction);
			w.WriteStartArray("mp");
			w.WriteStartObject();
			w.WriteNumber("appid", CardMarketApp);
			w.WriteString("market_hash_name", order.Hash);
			w.WriteNumber("eCurrency", order.Currency);
			w.WriteNumber("price_total", order.Price);
			w.WriteNumber("quantity", 1);
			w.WriteNumber("tradefee_tax", order.Tax);

			if (confirmation is not ("" or "0")) {
				w.WriteString("confirmation_id", confirmation);
			}

			if (order.Wallet.Saved is { Address.Length: > 0 } b) {
				w.WriteStartObject("billing_address");
				w.WriteString("first_name", b.FirstName);
				w.WriteString("last_name", b.LastName);
				w.WriteString("address1", b.Address);
				w.WriteString("address2", b.AddressTwo);
				w.WriteString("city", b.City);
				w.WriteString("us_state", b.State);
				w.WriteString("country_code", b.Country);
				w.WriteString("postcode", b.PostalCode);
				w.WriteEndObject();
			}

			w.WriteBoolean("bSaveAddress", true);
			w.WriteEndObject();
			w.WriteEndArray();
			w.WriteEndObject();
		}

		return Encoding.UTF8.GetString(stream.ToArray());
	}

	private const uint CardMarketApp = Modules.CardMarket.SteamItems;

	/// <summary>One order's status, as the market page's script asks for it.</summary>
	internal static Uri StatusQuery(string orderId) => new(WebSession.Community,
		$"/market/actions?q={StatusAction}&qp={Uri.EscapeDataString($"[{JsonSerializer.Serialize(orderId)}]")}");

	/// <summary>
	/// Whether the new action plainly did nothing: it isn't there (404, 405, 410, 501), or Steam turned the request itself down
	/// unread (400, or eResult 8 - a parameter it doesn't take). Only then may the old address be given the same order.
	/// </summary>
	internal static bool DidNothing(WebSession.ActionAnswer a) =>
		a.Sent && !a.SignIn && ((a.Status is 400 or 404 or 405 or 410 or 501)
			|| ((a.Status is >= 200 and < 300) && (DataOf(a.Body) is { ValueKind: JsonValueKind.Object } d) && (NumberIn(d, "eResult") == 8) && (OrderIdIn(d) == null)));

	/// <summary>
	/// CreateBuyOrder's answer: {"data":{"eResult":1,"buy_orderid":"..."}}. Any order id means it went in. eResult 22 with a
	/// confirmation_id: to be confirmed first. A readable no with no order: refused. Anything else - no answer, success with no
	/// order, Steam's "timed out" - is unclear: it may have gone in.
	/// </summary>
	internal static Order ReadCreated(WebSession.ActionAnswer a) {
		if ((a.Status is < 200 or >= 300) || DataOf(a.Body) is not { ValueKind: JsonValueKind.Object } data) {
			return new Order(OrderKind.Unclear, null, null, "");
		}

		if (OrderIdIn(data) is { } id) {
			return new Order(OrderKind.Placed, id, null, "");
		}

		long? result = NumberIn(data, "eResult");

		if ((result == 22) && data.TryGetProperty("confirmation_id", out JsonElement c) && (Text(c) is { Length: > 0 } confirm) && (confirm != "0")) {
			return new Order(OrderKind.Confirm, null, confirm, "");
		}

		if (result is null or 0 or 1 or 16 or 22) {
			return new Order(OrderKind.Unclear, null, null, "");
		}

		// This answer carries a code and no words, so the words are the market page's own reasons for it.
		bool open = result is 29 or 30;
		string why = data.TryGetProperty("bBelowMinimum", out JsonElement low) && (low.ValueKind == JsonValueKind.True) ? "the price is below the market's minimum"
			: result switch {
				25 => OverOrderLimit,
				29 or 30 => "You already have an active buy order for this item",
				78 => "the wallet can't hold an order at this price",
				_ => string.Create(CultureInfo.InvariantCulture, $"Steam said no (code {result})")
			};

		return new Order(OrderKind.Refused, null, null, why, open);
	}

	/// <summary>
	/// QueryBuyOrderStatus's answer: bought when it says purchased, for what amtSpent says. Still open or closed only when it
	/// says which (active); otherwise Active is -1 - never taken for "nothing bought". Null when it isn't such an answer.
	/// </summary>
	internal static OrderStatus? ReadNewStatus(string? json) {
		if (DataOf(json) is not { ValueKind: JsonValueKind.Object } data || (NumberIn(data, "eResult") != 1)) {
			return null;
		}

		bool bought = data.TryGetProperty("purchased", out JsonElement p) && (p.ValueKind == JsonValueKind.True || (p.ValueKind == JsonValueKind.Number && Code(p) is > 0));
		bool said = data.TryGetProperty("purchased", out JsonElement q) && (q.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number);
		int active = !data.TryGetProperty("active", out JsonElement a) ? -1 : a.ValueKind switch {
			JsonValueKind.True => 1,
			JsonValueKind.False => 0,
			_ => Code(a) is { } n ? (int) Math.Clamp(n, 0, int.MaxValue) : -1
		};

		// 2.3.0: what's still to buy, when it says (a partly filled order of more than one).
		int remaining = NumberIn(data, "quantity_remaining") is long left ? (int) Math.Clamp(left, 0, int.MaxValue) : -1;

		return new OrderStatus(active, bought ? (int) Math.Clamp(NumberIn(data, "cPurchases") ?? 1, 1, int.MaxValue) : said ? 0 : -1,
			bought ? Math.Max(0, NumberIn(data, "amtSpent") ?? 0) : 0, remaining);
	}

	/// <summary>2.3.0: QueryBuyOrderStatus's eResult 8 for an order: one that finished long ago - closed, but whether it bought isn't said.</summary>
	internal static bool ReadFinished(string? json) =>
		DataOf(json) is { ValueKind: JsonValueKind.Object } data && (NumberIn(data, "eResult") == 8);

	/// <summary>CancelBuyOrder's answer: {"data":1}, or the same code in an object. Anything else: not taken back.</summary>
	internal static bool ReadCancelled(WebSession.ActionAnswer a) =>
		(a.Status is >= 200 and < 300) && DataOf(a.Body) is { } data
		&& (data.ValueKind == JsonValueKind.Object ? NumberIn(data, "eResult") == 1 : (data.ValueKind == JsonValueKind.Number) && (Code(data) == 1));

	/// <summary>Place an order (or send it again with its confirmation): the new action, then - only if that did nothing - the old address.</summary>
	private async Task<(Order Order, bool Sent, string? Body)> SendOrderAsync(Modules.BuyOrder order, string confirmation, Uri page, CancellationToken t) {
		WebSession.ActionAnswer a = await _web.ActionAsync(CreateBody(order, confirmation), must: confirmation != "0", t).ConfigureAwait(false);

		if (!DidNothing(a)) {
			// Sent to sign in: Steam did nothing with it.
			return (ReadCreated(a), a.Sent && !a.SignIn, a.Body);
		}

		Log.Debug($"buy order: the market's new address did nothing (status {a.Status}) - sent to the old one", bot.Name);

		(string? body, bool sent) = await _web.PostAsync(new Uri(WebSession.Community, "/market/createbuyorder/"), OrderForm(order, confirmation), page, t).ConfigureAwait(false);

		return (ReadOrder(body), sent, body);
	}

	/// <summary>Take an order back: the new action, then the old address unless it worked - taking back twice does no harm.</summary>
	private async Task<(bool Cancelled, string? Body)> CancelAsync(string orderId, Uri? page, CancellationToken t) {
		WebSession.ActionAnswer a = await _web.ActionAsync(Seller.ActionBody(CancelAction, orderId), must: true, t).ConfigureAwait(false);

		if (ReadCancelled(a)) {
			return (true, a.Body);
		}

		(string? body, _) = await _web.PostAsync(new Uri(WebSession.Community, "/market/cancelbuyorder/"),
			new Dictionary<string, string>(StringComparer.Ordinal) { ["buy_orderid"] = orderId }, page, t).ConfigureAwait(false);

		return (ReadCancel(body), body);
	}

	/// <summary>The "data" of one of the market's answers. Null when it isn't one.</summary>
	private static JsonElement? DataOf(string? body) {
		if (string.IsNullOrWhiteSpace(body)) {
			return null;
		}

		try {
			using JsonDocument doc = JsonDocument.Parse(body);

			return (doc.RootElement.ValueKind == JsonValueKind.Object) && doc.RootElement.TryGetProperty("data", out JsonElement data) ? data.Clone() : null;
		} catch (JsonException) {
			return null;
		}
	}

	private static long? NumberIn(JsonElement data, string name) => data.TryGetProperty(name, out JsonElement e) ? Code(e) : null;

	/// <summary>The order id in a CreateBuyOrder answer, when there is a real one (not missing, not 0).</summary>
	private static string? OrderIdIn(JsonElement data) =>
		data.TryGetProperty("buy_orderid", out JsonElement e) && (Text(e) is { } id)
		&& ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong n) && (n > 0) ? id : null;
}
