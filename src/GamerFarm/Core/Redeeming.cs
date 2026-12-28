using System.Globalization;
using System.Text.Json;
using SteamKit2;
using SteamKit2.Internal;

namespace GamerFarm.Core;

/// <summary>What Steam said when a key was handed to it.</summary>
/// <param name="Wallet">2.2.3: the answer is about a Steam wallet code, redeemed on the store after Steam said the key
/// couldn't go through the client (<see cref="Redeeming.WalletIfClientRefusedAsync"/>).</param>
public readonly record struct RedeemResult(EPurchaseResultDetail Detail, string Message, List<uint> Packages, bool Wallet = false) {
	public bool Ok => Detail == EPurchaseResultDetail.NoDetail;

	/// <summary>
	/// Worth passing to a different account.
	///
	/// The distinction matters: "already owned" or "region locked" means the key is fine and this account is the
	/// wrong one, so somewhere else should try. "Bad activation code" means the key itself is dead and passing it
	/// around just burns Steam's per-account failure allowance - which is what gets an account locked out of
	/// redeeming entirely for an hour.
	/// </summary>
	public bool WorthAnotherAccount => Detail is EPurchaseResultDetail.AlreadyPurchased
		or EPurchaseResultDetail.RestrictedCountry
		or EPurchaseResultDetail.DoesNotOwnRequiredApp
		or EPurchaseResultDetail.CannotRedeemCodeFromClient

		// 2.2.3: a wallet code in another currency or for another country, or an account with no wallet to put it in -
		// the code is fine, another account may take it. So may one whose wallet isn't full or locked.
		or EPurchaseResultDetail.WalletCurrencyMismatch
		or EPurchaseResultDetail.StoreBillingCountryMismatch
		or EPurchaseResultDetail.RegionNotSupported
		or EPurchaseResultDetail.NoWallet
		or EPurchaseResultDetail.WouldExceedMaxWallet
		or EPurchaseResultDetail.AccountLocked

		// These two say nothing about the key - they say this ACCOUNT can't answer right now, which is the
		// clearest possible reason to hand the key to the next one. Stopping the walk here meant one account
		// sitting in Steam's hour-long activation cooldown blocked every other account from trying.
		or EPurchaseResultDetail.RateLimited
		or EPurchaseResultDetail.Timeout;

	/// <summary>The key is fine, and this account will never be able to use it - unlike a rate limit or a timeout, which pass.</summary>
	public bool NotForThisAccount => Detail is EPurchaseResultDetail.AlreadyPurchased
		or EPurchaseResultDetail.RestrictedCountry
		or EPurchaseResultDetail.DoesNotOwnRequiredApp
		or EPurchaseResultDetail.CannotRedeemCodeFromClient
		or EPurchaseResultDetail.WalletCurrencyMismatch
		or EPurchaseResultDetail.StoreBillingCountryMismatch
		or EPurchaseResultDetail.RegionNotSupported
		or EPurchaseResultDetail.NoWallet;
}

/// <summary>
/// Product keys.
///
/// Steam counts failed activations per account and locks an account out of redeeming for an hour once it has
/// seen too many, so the interesting part is not sending the key - it is knowing when NOT to. A key that came
/// back "already owned" is a good key on the wrong account and should move on to the next one; a key that came
/// back "bad code" is dead, and trying it on five more accounts is how all five get locked out.
/// </summary>
public static class Redeeming {
	/// <summary>Roughly what a Steam key looks like, so obvious rubbish never costs an activation attempt.</summary>
	public static bool LooksLikeKey(string key) {
		if (string.IsNullOrWhiteSpace(key)) {
			return false;
		}

		key = key.Trim();

		// The usual shapes: AAAAA-BBBBB-CCCCC, the longer 5x5, and the unhyphenated 15-30 char run.
		int dashes = key.Count(static c => c == '-');
		int alnum = key.Count(char.IsLetterOrDigit);

		return (alnum >= 15) && (alnum <= 30) && (dashes <= 4) && key.All(static c => char.IsLetterOrDigit(c) || (c == '-'));
	}

	public static async Task<RedeemResult> RedeemAsync(Bot bot, string key, CancellationToken ct = default) {
		if (!bot.IsOnline) {
			return new RedeemResult(EPurchaseResultDetail.Timeout, "not logged in", []);
		}

		ClientMsgProtobuf<CMsgClientRegisterKey> request = new(EMsg.ClientRegisterKey) {
			SourceJobID = bot.Client.GetNextJobID(),
			Body = { key = key.Trim() }
		};

		TaskCompletionSource<RedeemResult> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

		void OnPurchase(SteamApps.PurchaseResponseCallback cb) {
			if (cb.JobID != request.SourceJobID) {
				return;
			}

			List<uint> packages = [];
			string name = "";

			try {
				// The receipt is a key-value blob; the packages are under "lineitems".
				KeyValue items = cb.PurchaseReceiptInfo["lineitems"];

				foreach (KeyValue item in items.Children) {
					uint packageId = item["PackageID"].AsUnsignedInteger();

					if (packageId == 0) {
						packageId = item["packageID"].AsUnsignedInteger();
					}

					if (packageId != 0) {
						packages.Add(packageId);
					}

					string itemName = item["ItemDescription"].AsString() ?? "";

					if (!string.IsNullOrEmpty(itemName) && (name.Length == 0)) {
						name = itemName;
					}
				}
			} catch (Exception e) {
				// A receipt we can't read doesn't change whether it worked.
				Log.Failed("couldn't read the key activation receipt", e, bot.Name);
			}

			answer.TrySetResult(new RedeemResult(cb.PurchaseResultDetail, Describe(cb.PurchaseResultDetail, name), packages));
		}

		using IDisposable subscription = bot.SubscribeCallback<SteamApps.PurchaseResponseCallback>(OnPurchase);
		bot.Client.Send(request);

		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
		timeout.CancelAfter(TimeSpan.FromSeconds(30));

		try {
			await using (timeout.Token.Register(() => answer.TrySetResult(new RedeemResult(EPurchaseResultDetail.Timeout, "Steam didn't answer", []))).ConfigureAwait(false)) {
				RedeemResult result = await answer.Task.ConfigureAwait(false);

				// Never the key itself - just what Steam said about it.
				if (!result.Ok) {
					Log.Debug($"key activation refused: {result.Detail} ({result.Message})", bot.Name);
				}

				// 2.2.3: a Steam wallet code comes back "can't redeem from the client" - on every account. It goes to this
				// account's wallet on the store instead, the way ASF does with AssumeWalletKeyOnBadActivationCode.
				return await WalletIfClientRefusedAsync(result, key, (url, form, referer, token) => bot.Web.PostTrackedAsync(url, form, referer, token, errorVerdict: true),
					bot.Name, ct).ConfigureAwait(false);
			}
		} catch (Exception e) {
			Log.Failed("key activation failed", e, bot.Name);

			return new RedeemResult(EPurchaseResultDetail.Timeout, Log.Scrub(e.Message), []);
		}
	}

	/// <summary>A signed-in POST to the store: the answer's body, and whether the request ever left this PC.</summary>
	public delegate Task<(string? Body, bool Sent)> StorePost(Uri url, Dictionary<string, string> form, Uri referer, CancellationToken ct);

	/// <summary>The store's own "Redeem a Steam Wallet code" page, and the call its button makes.</summary>
	internal static readonly Uri WalletPage = new(WebSession.Store, "/account/redeemwalletcode");

	internal static readonly Uri WalletRedeem = new(WebSession.Store, "/account/ajaxredeemwalletcode");

	/// <summary>
	/// 2.2.3: Steam refused the key in the client as a code the client can't redeem - which is what it says about every
	/// Steam wallet code. Passed to the next account, it said the same there, and on every account after. So it goes to
	/// THIS account's wallet instead, on the store (POST /account/ajaxredeemwalletcode with wallet_code; the web session
	/// adds the sessionid). Any other answer comes back as it was.
	/// </summary>
	internal static async Task<RedeemResult> WalletIfClientRefusedAsync(RedeemResult keyResult, string code, StorePost post, string account, CancellationToken ct) {
		if (keyResult.Detail != EPurchaseResultDetail.CannotRedeemCodeFromClient) {
			return keyResult;
		}

		Log.Info(new Said("Steam says this is a wallet code - adding it to this account's wallet"), account);

		RedeemResult wallet;

		try {
			(string? body, bool sent) = await post(WalletRedeem, new Dictionary<string, string> { ["wallet_code"] = code.Trim() }, WalletPage, ct).ConfigureAwait(false);
			wallet = ReadWalletReply(body, sent);
		} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
			throw;
		} catch (Exception e) {
			Log.Debug($"wallet code: {Log.Describe(e)}", account);
			wallet = new RedeemResult(EPurchaseResultDetail.Timeout, "no answer from the Steam store", [], true);
		}

		if (wallet.Ok) {
			Log.Good(new Said("wallet code: {0}", wallet.Message), account);
		} else {
			Log.Info(new Said("wallet code not added: {0}", wallet.Message), account);
			Log.Debug($"wallet code refused: {wallet.Detail}", account);
		}

		return wallet;
	}

	/// <summary>
	/// The store's answer to a wallet code: <c>{"success":1,"detail":0,"formattednewwalletbalance":"$25.00"}</c> when it went
	/// in. Its "success" can say 1 when it didn't, so "detail" decides; a failure with no reason is a bad code, and only
	/// Steam's rate limit (84) is "try later". No answer, or one that isn't that JSON (a sign-in page), is "try again later":
	/// it never reached the code.
	/// </summary>
	internal static RedeemResult ReadWalletReply(string? body, bool sent) {
		if (body == null) {
			return new RedeemResult(EPurchaseResultDetail.Timeout, sent ? "no answer from the Steam store" : "couldn't reach the Steam store - not signed in to it right now", [], true);
		}

		int success = 0, detail = 0;
		string balance = "";

		try {
			using JsonDocument doc = JsonDocument.Parse(body);
			JsonElement root = doc.RootElement;

			if (root.ValueKind != JsonValueKind.Object) {
				return Unreadable();
			}

			if (!root.TryGetProperty("success", out _)) {
				return Unreadable();   // not the redeem call's answer at all
			}

			success = Number(root, "success");
			detail = Number(root, "detail");

			if (root.TryGetProperty("formattednewwalletbalance", out JsonElement b) && (b.ValueKind == JsonValueKind.String)) {
				balance = b.GetString()?.Trim() ?? "";

				if (balance.Length > 40) {
					balance = balance[..40];
				}
			}
		} catch (JsonException) {
			return Unreadable();
		}

		if ((detail == 0) && (success == 1)) {
			return new RedeemResult(EPurchaseResultDetail.NoDetail, balance.Length > 0 ? $"added to the wallet - balance now {Log.Scrub(balance)}" : "added to the wallet", [], true);
		}

		// Steam's "rate limit exceeded" (84), as the result or as the reason: this account, not now.
		if ((success == 84) || (detail == 84)) {
			return new RedeemResult(EPurchaseResultDetail.RateLimited, DescribeWallet(EPurchaseResultDetail.RateLimited), [], true);
		}

		if (detail == 0) {
			// Failed with no reason given: a bad code, as ArchiSteamFarm takes it. Left for later instead, it was tried on every
			// account, round after round - each try one of that account's failed redeems, until Steam locks it out of redeeming.
			return new RedeemResult(EPurchaseResultDetail.BadActivationCode, $"the Steam store refused the code (result {success.ToString(CultureInfo.InvariantCulture)})", [], true);
		}

		EPurchaseResultDetail why = (EPurchaseResultDetail) detail;

		return new RedeemResult(why, DescribeWallet(why), [], true);

		static RedeemResult Unreadable() => new(EPurchaseResultDetail.Timeout, "the Steam store's answer couldn't be read", [], true);

		static int Number(JsonElement root, string name) =>
			root.TryGetProperty(name, out JsonElement v) && (v.ValueKind == JsonValueKind.Number) && v.TryGetInt32(out int n) ? n
			: root.TryGetProperty(name, out v) && (v.ValueKind == JsonValueKind.String) && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n
			: 0;
	}

	/// <summary>The store's refusals of a wallet code, in words.</summary>
	private static string DescribeWallet(EPurchaseResultDetail detail) => detail switch {
		EPurchaseResultDetail.BadActivationCode => "that isn't a valid wallet code",
		EPurchaseResultDetail.DuplicateActivationCode => "that wallet code has already been used",
		EPurchaseResultDetail.WalletCurrencyMismatch => "the code is in a different currency from this account's wallet",
		EPurchaseResultDetail.StoreBillingCountryMismatch or EPurchaseResultDetail.RegionNotSupported or EPurchaseResultDetail.RestrictedCountry
			=> "the code is for another country or region",
		EPurchaseResultDetail.NoWallet => "this account has no Steam wallet yet",
		EPurchaseResultDetail.WouldExceedMaxWallet => "it would take this account's wallet over Steam's limit",
		EPurchaseResultDetail.AccountLocked => "this account is locked",
		EPurchaseResultDetail.RateLimited => "Steam has rate-limited this account's codes - it needs about an hour",
		_ => Describe(detail, "")
	};

	/// <summary>Steam's result codes in words, because "EPurchaseResultDetail.RateLimited" helps nobody.</summary>
	private static string Describe(EPurchaseResultDetail detail, string itemName) => detail switch {
		EPurchaseResultDetail.NoDetail => string.IsNullOrEmpty(itemName) ? "activated" : $"activated - {itemName}",
		EPurchaseResultDetail.AlreadyPurchased => "this account already owns it",
		EPurchaseResultDetail.BadActivationCode => "that isn't a valid key",
		EPurchaseResultDetail.DuplicateActivationCode => "that key has already been used",
		EPurchaseResultDetail.RestrictedCountry => "the key is locked to another region",
		EPurchaseResultDetail.RateLimited => "Steam has rate-limited this account's activations - it needs about an hour",
		EPurchaseResultDetail.DoesNotOwnRequiredApp => "this account doesn't own the base game the key needs",
		EPurchaseResultDetail.Timeout => "Steam didn't answer in time",
		EPurchaseResultDetail.CancelledByUser => "cancelled",
		_ => detail.ToString()
	};

	/// <summary>
	/// Hand a key to whichever account can actually use it.
	///
	/// Stops the moment one activates it, and stops dead on a bad or used key rather than working through the
	/// whole list - each account that tries a dead key spends one of its own activation attempts on it.
	/// </summary>
	public static async Task<string> RedeemAcrossAsync(IEnumerable<Bot> bots, string key, CancellationToken ct = default) {
		if (!LooksLikeKey(key)) {
			return $"'{key}' doesn't look like a Steam key";
		}

		List<string> lines = [];

		foreach (Bot bot in bots.Where(static b => b.IsOnline)) {
			RedeemResult result = await RedeemAsync(bot, key, ct).ConfigureAwait(false);
			lines.Add($"  {bot.Name,-12} {result.Message}");

			if (result.Ok) {
				if (result.Packages.Count > 0) {
					lines.Add($"               package(s) {string.Join(", ", result.Packages.Select(static p => p.ToString(CultureInfo.InvariantCulture)))}");
				}

				break;
			}

			if (!result.WorthAnotherAccount) {
				break;   // the key is the problem, not the account
			}

			await Task.Delay(Rng.Seconds(3, 8), ct).ConfigureAwait(false);
		}

		return lines.Count == 0 ? "no account is logged in" : $"{key}\n{string.Join('\n', lines)}";
	}

	/// <summary>
	/// Work the queue, one key at a time, slowly.
	///
	/// Deliberately unhurried: the reason keys are queued at all is that Steam counts activations per account and
	/// stops answering after a handful, so hammering the queue is how every key in it gets wasted. One key a
	/// minute is far below anything Steam objects to, and a queue is patient by nature.
	/// </summary>
	public static async Task WorkQueueAsync(IEnumerable<Bot> bots, CancellationToken ct = default) {
		// One worker at a time, whoever drives it. Which account drives the queue is decided afresh every 30 seconds, and
		// when that changes mid-key (the driver signs out, one earlier in the list signs in) the new one started on the
		// same key the old one was still activating - two activations of one key. The one that finds it busy just goes.
		if (!Working.Wait(0, CancellationToken.None)) {
			return;
		}

		try {
			await WorkQueueLockedAsync(bots, ct).ConfigureAwait(false);
		} finally {
			Working.Release();
		}
	}

	private static readonly SemaphoreSlim Working = new(1, 1);

	private static async Task WorkQueueLockedAsync(IEnumerable<Bot> bots, CancellationToken ct) {
		if (!KeyQueue.DueNow()) {
			return;
		}

		List<Bot> all = [.. bots];

		// Only accounts that are signed in AND, on a human-mode account, up in their own day and warmed up. Activating a key on
		// an account that is asleep - invisible, logged off for the night, or done for the day - is a person redeeming in his sleep.
		// Nor while you're playing on a human-mode account, or it's finishing up (StandsBack).
		List<Bot> online = [.. all.Where(static b => b.IsOnline && GamerFarm.Modules.HumanMode.UpFor(b) && !GamerFarm.Modules.HumanGate.StandsBack(b))];

		if (online.Count == 0) {
			return;
		}

		static bool Untried(Bot b, IReadOnlyList<string> refused) => !refused.Contains(b.Name, StringComparer.OrdinalIgnoreCase);

		// A key queued for one named account goes to that account and no other, however long it has to wait for it. Any
		// other goes to the accounts that haven't already said it isn't for them.
		if (KeyQueue.Next((account, refused) => (account == null) ? online.Exists(b => Untried(b, refused))
			: online.Exists(b => b.Name.Equals(account, StringComparison.OrdinalIgnoreCase))) is not { } next) {
			return;
		}

		string key = next.Key;

		online = next.Account != null
			? [.. online.Where(b => b.Name.Equals(next.Account, StringComparison.OrdinalIgnoreCase))]
			: [.. online.Where(b => Untried(b, next.RefusedBy))];

		KeyQueue.Spent();   // whatever happens below, the next one waits its own jittered gap
		bool first = true;

		foreach (Bot bot in online) {
			ct.ThrowIfCancellationRequested();

			// Not straight on to the next account the second one refuses.
			if (!first) {
				await Task.Delay(Rng.Seconds(3, 8), ct).ConfigureAwait(false);
			}

			first = false;

			RedeemResult result = await RedeemAsync(bot, key, ct).ConfigureAwait(false);

			if (result.Ok && result.Wallet) {
				Log.Good(new Said("added a queued wallet code to the wallet  ({0} left in the queue)", KeyQueue.Count - 1), bot.Name);
				KeyQueue.Done(key);

				return;
			}

			if (result.Ok) {
				Log.Reward(result.Packages.Count > 0
					? new Said("activated a queued key - package(s) {0} ({1} left)", string.Join(", ", result.Packages), KeyQueue.Count - 1)
					: new Said("activated a queued key  ({0} left in the queue)", KeyQueue.Count - 1), bot.Name, topic: Topic.FreeStuff);
				KeyQueue.Done(key);

				return;
			}

			// Rate-limited means "not this account, not now" - which is the whole reason the queue exists. Any
			// other refusal worth passing on just moves down the list of accounts.
			if (result.Detail == EPurchaseResultDetail.RateLimited) {
				continue;
			}

			// A key meant for one account has no other account to move on to. "Already owned" or "wrong region" on
			// it will say the same thing every time, and each retry spends one of that account's failed-activation
			// allowance - so only "Steam didn't answer" is worth another go later.
			bool pinned = (next.Account != null) && (result.Detail != EPurchaseResultDetail.Timeout);

			if (!result.WorthAnotherAccount || pinned) {
				Log.Info(new Said("dropping a queued key - {0}  ({1} left)", result.Message, KeyQueue.Count - 1), bot.Name);
				KeyQueue.Done(key);   // the key is dead, not the account

				return;
			}

			// Owned already, another region's: this account is never asked about it again. It used to be, at every retry
			// until the eighth - each one a failed activation on every account, for a key none of them could ever use.
			if (result.NotForThisAccount && KeyQueue.RefusedOn(key, bot.Name, all.Select(static b => b.Name))) {
				Log.Info(new Said("dropping a queued key - none of your accounts can use it  ({0} left)", KeyQueue.Count - 1), bot.Name);
				KeyQueue.Done(key);

				return;
			}
		}

		// Nobody could take it. Back of the queue, with a cooldown.
		KeyQueue.Defer(key);
	}
}
