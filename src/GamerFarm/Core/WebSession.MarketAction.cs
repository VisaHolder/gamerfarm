using System.Net;
using System.Text;

namespace GamerFarm.Core;

public sealed partial class WebSession {
	/// <summary>The rebuilt market's one address for its queries (GET ?q=) and its changes (POST {"m":..,"mp":[..]}).</summary>
	internal static readonly Uri MarketActions = new(Community, "/market/actions");

	/// <summary>
	/// 2.1.8: what one of the rebuilt market's changes came to. <paramref name="Body"/> null: none came back. <paramref name="Status"/>
	/// 0: no answer (not sent, a timeout, the network). <paramref name="SignIn"/>: Steam sent it to sign in - a redirect, or a 401 -
	/// so nothing was done. <paramref name="Sent"/>: it left this PC, so Steam may have acted on it even with no answer.
	/// </summary>
	public readonly record struct ActionAnswer(string? Body, int Status, bool SignIn, bool Sent);

	/// <summary>
	/// 2.1.8: one of the rebuilt market's changes, as its own page's script sends it: POST /market/actions with the JSON body
	/// {"m":"&lt;Action&gt;","mp":[..]}, x-valve-request-type: mutationAction, and the account's own cookies. Never followed
	/// through a redirect (one is "not signed in") and never sent twice - a change that may have gone through isn't retried.
	/// Counts against the hourly market cap like every signed-in market request; past it, not sent - unless it finishes
	/// something already sent (<paramref name="must"/>: taking a buy order back, one the owner confirmed).
	/// </summary>
	internal async Task<ActionAnswer> MarketActionAsync(string json, CancellationToken ct, bool must = false) {
		if (NeedsRefresh && !await RefreshAsync(!Ready, ct).ConfigureAwait(false)) {
			return new ActionAnswer(null, 0, false, false);
		}

		if (!Limiters.MarketTurn(_bot.Name, DateTime.UtcNow, must)) {
			Log.DebugOnChange($"marketcap:{_bot.Name}", $"market requests held back: {Limiters.MarketPerHour} sent in the last hour", _bot.Name);

			return new ActionAnswer(null, 0, false, false);
		}

		HttpClient http;

		lock (_noRedirectGate) {
			http = _noRedirect ??= NoRedirectClient();
		}

		bool sent = false;

		try {
			using HttpResponseMessage? response = await PacedAsync(() => Limiters.WebAsync(Community.Host, async () => {
				using HttpRequestMessage request = new(HttpMethod.Post, MarketActions) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
				request.Headers.TryAddWithoutValidation(MarketSearch.RequestTypeHeader, "mutationAction");
				request.Headers.Referrer = new Uri(Community, "/market/");
				sent = true;

				return await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
			}), ct).ConfigureAwait(false);

			if (response == null) {
				NoteSkippedForRateLimit(MarketActions);

				return new ActionAnswer(null, 0, false, false);
			}

			int status = (int) response.StatusCode;

			if ((status is >= 300 and < 400) || (response.StatusCode == HttpStatusCode.Unauthorized)) {
				Ready = false;   // renewed before the next request
				Log.Debug($"POST /market/actions -> {status}: not signed in", _bot.Name);

				return new ActionAnswer(null, status, true, true);
			}

			if (response.StatusCode == HttpStatusCode.TooManyRequests) {
				TimeSpan shut = Limiters.NoteRateLimited(Community.Host, true);

				if (shut > TimeSpan.Zero) {
					Log.Warn(new Said("{0} is rate-limiting - all accounts wait {1}", Community.Host, Fmt.Hm((int) shut.TotalMinutes)), _bot.Name);
				}

				return new ActionAnswer(null, status, false, true);
			}

			string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

			if (response.IsSuccessStatusCode) {
				Limiters.NoteWebOk(Community.Host, true);
			} else {
				Log.Debug($"POST /market/actions -> {status}" + (body.Length > 0 && !json.Contains("billing_address", StringComparison.Ordinal) ? $"  {Log.Scrub(FailureText(body))}" : ""), _bot.Name);
			}

			return new ActionAnswer(body, status, false, true);
		} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
			throw;
		} catch (Exception e) {
			Log.Debug($"POST /market/actions failed: {Log.Describe(e)}", _bot.Name);

			return new ActionAnswer(null, 0, false, sent);
		}
	}
}
