using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GamerFarm.Core;

/// <summary>
/// 2.1.8: changing a listing's price where it stands - the rebuilt market's own UpdateSellListingPrice, as its "Change price"
/// dialog sends it - instead of taking the listing down and putting it up again. The item never leaves the market, the
/// listing keeps its place, and a lower price is one confirmation instead of a take-down and a new listing.
/// </summary>
/// <remarks>
/// Steam's page (2026-12-10): POST /market/actions {"m":"UpdateSellListingPrice","mp":[listing id, what the seller gets in
/// cents, the listing's currency id]} answers {"data":{eResult, eUpdateResult, bRequiresConfirmation, eConfirmationMethod,
/// nPrice}} - done when eResult and eUpdateResult are both 1. A lower price waits for a confirmation (method 2: the Steam app,
/// confirmation type 14 for the listing). {"m":"DiscardSellListingPriceChange","mp":[listing id]} drops one that waits
/// (data 1). Each listing says whether a change waits (has_pending_price_change) and when its price may change again
/// (time_can_reprice). Anything in an answer that isn't clear is taken as "not known what happened" - never as done.
/// </remarks>
public static partial class Seller {
	/// <summary>What asking for a new price came to.</summary>
	public enum PriceChange {
		/// <summary>The new price is up.</summary>
		Changed,

		/// <summary>Steam took it, and it waits for a confirmation in the Steam app (or the account's authenticator here).</summary>
		NeedsPhone,

		/// <summary>Steam took it, and it waits for a confirmation some other way (the page says by email).</summary>
		NeedsEmail,

		/// <summary>Not asked: Steam's cooldown - the price can't change again until <see cref="PriceChangeAnswer.Until"/>.</summary>
		Cooldown,

		/// <summary>Not asked: a new price for it already waits on a confirmation - never one on top of another.</summary>
		Pending,

		/// <summary>Steam said no (its code in <see cref="PriceChangeAnswer.Code"/>).</summary>
		Refused,

		/// <summary>Not signed in - nothing was done; the session renews by itself.</summary>
		NotSignedIn,

		/// <summary>Steam turned the action down by name (400/404): it isn't there - take down and list again instead.</summary>
		NotThere,

		/// <summary>Not sent at all (no session, the hourly market cap, Steam rate-limiting, the listing's money not known).</summary>
		NotSent,

		/// <summary>Sent, but the answer wasn't clear (or none came): it may or may not have happened - nothing more is done.</summary>
		Unclear
	}

	/// <param name="Code">Steam's own code when it said no (eUpdateResult, or eResult); the HTTP status when it's unclear.</param>
	/// <param name="Until">The end of Steam's cooldown, for <see cref="PriceChange.Cooldown"/>.</param>
	public sealed record PriceChangeAnswer(PriceChange Outcome, int Code = 0, DateTime? Until = null) {
		/// <summary>Steam took the new price - up now, or waiting on a confirmation.</summary>
		public bool Taken => Outcome is PriceChange.Changed or PriceChange.NeedsPhone or PriceChange.NeedsEmail;
	}

	internal const string ChangePriceAction = "UpdateSellListingPrice", DiscardPriceAction = "DiscardSellListingPriceChange";

	/// <summary>Steam's confirmation method for the Steam app (mobile).</summary>
	internal const int ConfirmInApp = 2;

	/// <summary>
	/// The body of one of the market's changes: {"m":"UpdateSellListingPrice","mp":["8966930136410206764",4,2020]} - the
	/// listing id as a string (it's past what a script's number holds), the cents and the currency as numbers.
	/// </summary>
	internal static string ActionBody(string action, params object[] args) {
		using MemoryStream stream = new();

		using (Utf8JsonWriter w = new(stream)) {
			w.WriteStartObject();
			w.WriteString("m", action);
			w.WriteStartArray("mp");

			foreach (object a in args) {
				switch (a) {
					case string s:
						w.WriteStringValue(s);

						break;
					case int n:
						w.WriteNumberValue(n);

						break;
					case ulong id:
						w.WriteStringValue(id.ToString(CultureInfo.InvariantCulture));

						break;
					default:
						throw new ArgumentException($"no JSON for {a.GetType().Name}");
				}
			}

			w.WriteEndArray();
			w.WriteEndObject();
		}

		return Encoding.UTF8.GetString(stream.ToArray());
	}

	/// <summary>
	/// Why this listing's price isn't asked to change now, from what Steam said of it: a new price already waits on a
	/// confirmation, or Steam's cooldown hasn't run out. Null: it may be asked.
	/// </summary>
	public static PriceChangeAnswer? PriceChangeBlocked(Listing listing, DateTime now) =>
		listing.PendingPriceChange ? new PriceChangeAnswer(PriceChange.Pending)
		: listing.CanChangePriceAt is DateTime at && (at > now) ? new PriceChangeAnswer(PriceChange.Cooldown, Until: at)
		: null;

	/// <summary>
	/// The listing's own currency id, when it's the account's wallet currency (Steam numbers it 2000 and up: 2020 is CAD, wallet
	/// currency 20) - prices are worked out in the wallet's money, so a listing in any other is never repriced. Null otherwise.
	/// </summary>
	internal static int? ListingCurrency(Listing listing, int walletCurrency) =>
		(walletCurrency > 0) && ((listing.CurrencyId == walletCurrency + 2000) || (listing.CurrencyId == walletCurrency)) ? listing.CurrencyId : null;

	/// <summary>
	/// Steam's answer to UpdateSellListingPrice read, and nothing guessed: done only with eResult 1 and eUpdateResult 1; then
	/// bRequiresConfirmation true is waiting - on the Steam app with method 2, otherwise some other way. Sent to sign in (a
	/// redirect, a 401, eResult 21): not signed in. 400/404: the action isn't there. Any other no: refused, with Steam's code.
	/// No answer, or one that isn't this shape: unclear.
	/// </summary>
	internal static PriceChangeAnswer ReadPriceChange(WebSession.ActionAnswer a) {
		if (a.SignIn) {
			return new PriceChangeAnswer(PriceChange.NotSignedIn, a.Status);
		}

		if (!a.Sent) {
			return new PriceChangeAnswer(PriceChange.NotSent);
		}

		if (a.Status is 400 or 404) {
			return new PriceChangeAnswer(PriceChange.NotThere, a.Status);
		}

		if ((a.Status is < 200 or >= 300) || string.IsNullOrWhiteSpace(a.Body)) {
			return new PriceChangeAnswer(PriceChange.Unclear, a.Status);
		}

		if (DataOf(a.Body) is not { } data || (data.ValueKind != JsonValueKind.Object)) {
			return new PriceChangeAnswer(PriceChange.Unclear, a.Status);
		}

		int? result = Int(data, "eResult"), update = Int(data, "eUpdateResult");

		if (result == 21) {
			return new PriceChangeAnswer(PriceChange.NotSignedIn, 21);
		}

		if (result is null) {
			return new PriceChangeAnswer(PriceChange.Unclear, a.Status);
		}

		if ((result != 1) || (update != 1)) {
			return update is int u && (u != 1) ? new PriceChangeAnswer(PriceChange.Refused, u)
				: result != 1 ? new PriceChangeAnswer(PriceChange.Refused, result.Value)
				: new PriceChangeAnswer(PriceChange.Unclear, a.Status);
		}

		JsonValueKind needs = data.TryGetProperty("bRequiresConfirmation", out JsonElement r) ? r.ValueKind : JsonValueKind.Undefined;

		return needs switch {
			JsonValueKind.True => Int(data, "eConfirmationMethod") == ConfirmInApp ? new PriceChangeAnswer(PriceChange.NeedsPhone) : new PriceChangeAnswer(PriceChange.NeedsEmail),
			JsonValueKind.False or JsonValueKind.Undefined => new PriceChangeAnswer(PriceChange.Changed),
			_ => new PriceChangeAnswer(PriceChange.Unclear, a.Status)
		};
	}

	/// <summary>Steam's answer to DiscardSellListingPriceChange: true with data 1, false when Steam said no or the action isn't there, null when not known.</summary>
	internal static bool? ReadDiscard(WebSession.ActionAnswer a) {
		if (a.SignIn || !a.Sent) {
			return false;
		}

		if (a.Status is 400 or 404) {
			return false;
		}

		if ((a.Status is < 200 or >= 300) || string.IsNullOrWhiteSpace(a.Body) || (DataOf(a.Body) is not { } data)) {
			return null;
		}

		return Int(data, "") switch {
			1 => true,
			null => null,
			_ => false
		};
	}

	/// <summary>The answer's "data", cloned out of the document; null when the body isn't {"data":..}.</summary>
	private static JsonElement? DataOf(string body) {
		try {
			using JsonDocument doc = JsonDocument.Parse(body);

			return (doc.RootElement.ValueKind == JsonValueKind.Object) && doc.RootElement.TryGetProperty("data", out JsonElement d) ? d.Clone() : null;
		} catch (JsonException) {
			return null;
		}
	}

	/// <summary>A whole number - the element itself with no name, else its property - written as a number or a string; null otherwise.</summary>
	private static int? Int(JsonElement e, string name) {
		JsonElement v = name.Length == 0 ? e : (e.ValueKind == JsonValueKind.Object) && e.TryGetProperty(name, out JsonElement p) ? p : default;

		return v.ValueKind switch {
			JsonValueKind.Number => v.TryGetInt32(out int n) ? n : null,
			JsonValueKind.String => int.TryParse(v.GetString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int s) ? s : null,
			_ => null
		};
	}

	/// <summary>Until when Steam's market is taken not to have the action (it turned it down by name) - then it's take down and list again.</summary>
	private static DateTime _noInPlaceUntil = DateTime.MinValue;

	/// <summary>How long a "not there" holds before the action is tried again.</summary>
	internal static readonly TimeSpan NoInPlaceFor = TimeSpan.FromHours(6);

	/// <summary>Whether a price can be changed in place now - false for a while after Steam turned the action down by name.</summary>
	public static bool InPlaceAvailable(DateTime now) => now >= _noInPlaceUntil;

	/// <summary>For the checks: as if Steam had never turned the action down.</summary>
	internal static void ForgetNoInPlace() => _noInPlaceUntil = DateTime.MinValue;

	/// <summary>
	/// Ask Steam for a new price on one listing: <paramref name="youGetCents"/> is what the seller gets (Steam adds its fees on
	/// top). Asked only when it may be (<see cref="PriceChangeBlocked"/>), in the listing's own currency when that's the
	/// wallet's, never under a cent. Read with <see cref="ReadPriceChange"/>; Steam turning the action down by name is
	/// remembered for a while (<see cref="InPlaceAvailable"/>).
	/// </summary>
	public static async Task<PriceChangeAnswer> ChangePriceAsync(Bot bot, Listing listing, int youGetCents, CancellationToken ct) {
		if (PriceChangeBlocked(listing, DateTime.UtcNow) is { } blocked) {
			return blocked;
		}

		if ((listing.Id == 0) || (youGetCents < 1) || (WalletCurrency(bot) is not int wallet) || (ListingCurrency(listing, wallet) is not int currency)) {
			return new PriceChangeAnswer(PriceChange.NotSent);
		}

		WebSession.ActionAnswer answer = await bot.Web.MarketActionAsync(ActionBody(ChangePriceAction, listing.Id, youGetCents, currency), ct).ConfigureAwait(false);
		PriceChangeAnswer read = ReadPriceChange(answer);

		if (read.Outcome == PriceChange.NotThere) {
			_noInPlaceUntil = DateTime.UtcNow + NoInPlaceFor;
			Log.DebugOnChange("pricechange:notthere", $"market: Steam turned {ChangePriceAction} down by name ({answer.Status}) - prices are lowered by taking listings down and listing them again", bot.Name);
		} else if (read.Outcome is PriceChange.Refused or PriceChange.Unclear) {
			Log.Debug($"market: new price for listing {listing.Id} - {read.Outcome} ({read.Code}): {Log.Scrub(answer.Body is { Length: > 0 } b ? b[..Math.Min(200, b.Length)] : "no answer")}", bot.Name);
		}

		return read;
	}

	/// <summary>Drop the new price waiting on a listing: true when Steam dropped it, false when it said no, null when not known.</summary>
	public static async Task<bool?> DiscardPriceChangeAsync(Bot bot, Listing listing, CancellationToken ct) {
		if (listing.Id == 0) {
			return false;
		}

		WebSession.ActionAnswer answer = await bot.Web.MarketActionAsync(ActionBody(DiscardPriceAction, listing.Id), ct).ConfigureAwait(false);

		return ReadDiscard(answer);
	}

	/// <summary>
	/// New prices of these listings confirmed on the account's own authenticator (confirmation type 14, by listing id) - only
	/// those, never another confirmation. The listing ids confirmed; none when the authenticator isn't in gamer.farm.
	/// </summary>
	public static Task<List<ulong>> ConfirmPriceChangesAsync(Bot bot, IReadOnlyList<ulong> listingIds, CancellationToken ct) =>
		bot.ConfirmManyAsync(listingIds, ct, Confirmations.MarketPriceChange);

	// ── what's said ──────────────────────────────────────────────────────────
	/// <summary>
	/// "lowered Scout from 0.09 CAD to 0.04 CAD - unsold 22 days - confirm it in the Steam app" - a step down done in place, by
	/// how it stands: up now (the same line as ever), or waiting on the phone or another confirmation.
	/// </summary>
	public static Said LoweredSaid(string name, int days, int fromCents, int toCents, int currency, PriceChange outcome) => outcome switch {
		PriceChange.NeedsPhone => new Said("lowered {0} from {2} to {3} - unsold {1} days - confirm it in the Steam app", name, days, Spare.Money(fromCents, currency), Spare.Money(toCents, currency)),
		PriceChange.NeedsEmail => new Said("lowered {0} from {2} to {3} - unsold {1} days - Steam wants it confirmed (check your email)", name, days, Spare.Money(fromCents, currency), Spare.Money(toCents, currency)),
		_ => SpareListings.StepSaid(name, days, fromCents, toCents, currency)
	};

	/// <summary>
	/// "changed the price of Scout from 0.09 CAD to 0.04 CAD · you get 0.02 CAD - confirm it in the Steam app" - a price changed
	/// by 'market price', by how it stands.
	/// </summary>
	public static Said ChangedSaid(string name, int fromCents, int toCents, int youGetCents, int currency, PriceChange outcome) => outcome switch {
		PriceChange.NeedsPhone => new Said("changed the price of {0} from {1} to {2} · you get {3} - confirm it in the Steam app", name, Spare.Money(fromCents, currency), Spare.Money(toCents, currency), Spare.Money(youGetCents, currency)),
		PriceChange.NeedsEmail => new Said("changed the price of {0} from {1} to {2} · you get {3} - Steam wants it confirmed (check your email)", name, Spare.Money(fromCents, currency), Spare.Money(toCents, currency), Spare.Money(youGetCents, currency)),
		_ => new Said("changed the price of {0} from {1} to {2} · you get {3}", name, Spare.Money(fromCents, currency), Spare.Money(toCents, currency), Spare.Money(youGetCents, currency))
	};

	/// <summary>Why a new price didn't go through, in plain words - for the log and the 'market price' answer.</summary>
	public static Said NotChangedWhy(PriceChangeAnswer a) => a.Outcome switch {
		PriceChange.Cooldown when a.Until is DateTime until => new Said("Steam lets its price change again at {0}", (Func<string>) (() => Fmt.Clock(until))),
		PriceChange.Cooldown => new Said("Steam doesn't let its price change again yet"),
		PriceChange.Pending => new Said("a new price for it is already waiting to be confirmed in the Steam app"),
		PriceChange.Refused => new Said("Steam said no (code {0})", a.Code),
		PriceChange.NotSignedIn => new Said("not signed in to Steam's website right now - it signs in again by itself, try in a minute"),
		PriceChange.NotThere => new Said("Steam's market doesn't take price changes right now"),
		PriceChange.NotSent => new Said("not sent - try again in a while"),
		PriceChange.Unclear => new Said("Steam's answer wasn't clear - nothing more done; check the listing on Steam"),
		_ => default
	};
}
