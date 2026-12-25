using GamerFarm.Core;
using GamerFarm.Modules;
using SteamKit2;

/// <summary>
/// 2.2.3: a Steam wallet code redeemed on the store when the client refuses it, the wait before cards drop learned per
/// account, and "all cards done" sent once each time an account runs out. Fakes only - nothing reaches Steam.
/// </summary>
static class WalletDropsChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-wallet-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;

		try {
			// ── wallet codes: the store's answers ──
			RedeemResult added = Redeeming.ReadWalletReply("""{"success":1,"detail":0,"formattednewwalletbalance":"$25.00"}""", true);
			Check("wallet: went in - ok, a wallet answer, the new balance said", added.Ok && added.Wallet && added.Message.Contains("$25.00", StringComparison.Ordinal), added.Message);
			RedeemResult addedNoBalance = Redeeming.ReadWalletReply("""{"success":1,"detail":0}""", true);
			Check("wallet: went in without a balance - still ok", addedNoBalance.Ok && addedNoBalance.Message == "added to the wallet", addedNoBalance.Message);
			RedeemResult used = Redeeming.ReadWalletReply("""{"success":1,"detail":15}""", true);
			Check("wallet: 'success 1' with a reason is not a success - already used, not passed on", !used.Ok && (used.Detail == EPurchaseResultDetail.DuplicateActivationCode)
				&& !used.WorthAnotherAccount && used.Message.Contains("already been used", StringComparison.Ordinal), $"{used.Detail} {used.Message}");
			RedeemResult invalid = Redeeming.ReadWalletReply("""{"success":2,"detail":14}""", true);
			Check("wallet: invalid code - not passed on", (invalid.Detail == EPurchaseResultDetail.BadActivationCode) && !invalid.WorthAnotherAccount, $"{invalid.Detail}");
			RedeemResult currency = Redeeming.ReadWalletReply("""{"success":2,"detail":31}""", true);
			Check("wallet: another currency - passed on, and never this account again", (currency.Detail == EPurchaseResultDetail.WalletCurrencyMismatch)
				&& currency.WorthAnotherAccount && currency.NotForThisAccount && currency.Message.Contains("currency", StringComparison.Ordinal), $"{currency.Detail} {currency.Message}");
			RedeemResult country = Redeeming.ReadWalletReply("""{"success":2,"detail":"23"}""", true);
			Check("wallet: another country (detail as text) - passed on", (country.Detail == EPurchaseResultDetail.StoreBillingCountryMismatch) && country.WorthAnotherAccount, $"{country.Detail}");
			RedeemResult limited = Redeeming.ReadWalletReply("""{"success":2,"detail":53}""", true);
			Check("wallet: rate limited - passed on, but this account may try again", (limited.Detail == EPurchaseResultDetail.RateLimited) && limited.WorthAnotherAccount && !limited.NotForThisAccount, $"{limited.Detail}");
			RedeemResult limited84 = Redeeming.ReadWalletReply("""{"success":84}""", true);
			Check("wallet: Steam's 'rate limit exceeded' with no reason - rate limited", limited84.Detail == EPurchaseResultDetail.RateLimited, $"{limited84.Detail}");
			RedeemResult full = Redeeming.ReadWalletReply("""{"success":2,"detail":35}""", true);
			Check("wallet: would go over the wallet limit - passed on, this account kept for later", full.WorthAnotherAccount && !full.NotForThisAccount, $"{full.Detail}");
			RedeemResult noReason = Redeeming.ReadWalletReply("""{"success":2,"detail":0}""", true);
			RedeemResult noReasonAtAll = Redeeming.ReadWalletReply("""{"success":2}""", true);
			Check("wallet: failed with no reason - a bad code, as ArchiSteamFarm takes it: not passed on, not tried again later",
				new[] { noReason, noReasonAtAll }.All(static r => !r.Ok && (r.Detail == EPurchaseResultDetail.BadActivationCode) && !r.WorthAnotherAccount && !r.NotForThisAccount),
				$"{noReason.Detail} {noReasonAtAll.Detail}");
			RedeemResult detail84 = Redeeming.ReadWalletReply("""{"success":2,"detail":84}""", true);
			Check("wallet: 84 as the reason - rate limited, try later", detail84.Detail == EPurchaseResultDetail.RateLimited, $"{detail84.Detail}");
			RedeemResult unknown = Redeeming.ReadWalletReply("""{"result":"?"}""", true);
			RedeemResult page = Redeeming.ReadWalletReply("<html><body>Sign In</body></html>", true);
			RedeemResult array = Redeeming.ReadWalletReply("[1,2]", true);
			RedeemResult silent = Redeeming.ReadWalletReply(null, true);
			RedeemResult unsent = Redeeming.ReadWalletReply(null, false);
			Check("wallet: not the redeem answer, a sign-in page, odd JSON, no answer, never sent - all 'try later', none a dead code",
				new[] { unknown, page, array, silent, unsent }.All(static r => !r.Ok && r.Wallet && (r.Detail == EPurchaseResultDetail.Timeout)),
				string.Join(", ", new[] { unknown, page, array, silent, unsent }.Select(static r => r.Detail)));
			Check("wallet: never sent says so", unsent.Message.Contains("couldn't reach", StringComparison.Ordinal), unsent.Message);

			// ── wallet codes: when the store is asked ──
			List<(Uri Url, Dictionary<string, string> Form, Uri Referer)> posts = [];
			Redeeming.StorePost Answer(string? body, bool sent = true) => (url, form, referer, _) => {
				posts.Add((url, form, referer));

				return Task.FromResult((body, sent));
			};

			RedeemResult owned = new(EPurchaseResultDetail.AlreadyPurchased, "this account already owns it", []);
			RedeemResult kept = await Redeeming.WalletIfClientRefusedAsync(owned, "AAAAA-BBBBB-CCCCC", Answer("""{"success":1,"detail":0}"""), "w1", CancellationToken.None);
			Check("wallet: any other refusal - the store isn't asked, the answer stays", (posts.Count == 0) && (kept.Detail == EPurchaseResultDetail.AlreadyPurchased) && !kept.Wallet);
			RedeemResult game = new(EPurchaseResultDetail.NoDetail, "activated", [123]);
			Check("wallet: a key that activated - the store isn't asked",
				(await Redeeming.WalletIfClientRefusedAsync(game, "AAAAA-BBBBB-CCCCC", Answer("{}"), "w1", CancellationToken.None)).Packages.SequenceEqual([123u]) && (posts.Count == 0));

			RedeemResult client = new(EPurchaseResultDetail.CannotRedeemCodeFromClient, "CannotRedeemCodeFromClient", []);
			RedeemResult wallet = await Redeeming.WalletIfClientRefusedAsync(client, "  AAAAA-BBBBB-CCCCC ", Answer("""{"success":1,"detail":0,"formattednewwalletbalance":"12,34€"}"""), "w1", CancellationToken.None);
			Check("wallet: 'can't redeem from the client' - redeemed on the same account's wallet instead", wallet.Ok && wallet.Wallet && wallet.Message.Contains("12,34€", StringComparison.Ordinal), wallet.Message);
			Check("wallet: one POST to ajaxredeemwalletcode with the code trimmed, from the redeem page",
				(posts.Count == 1) && (posts[0].Url.ToString() == "https://store.steampowered.com/account/ajaxredeemwalletcode")
				&& (posts[0].Form.Count == 1) && (posts[0].Form["wallet_code"] == "AAAAA-BBBBB-CCCCC")
				&& (posts[0].Referer.ToString() == "https://store.steampowered.com/account/redeemwalletcode"),
				posts.Count == 0 ? "none" : $"{posts[0].Url} {string.Join("&", posts[0].Form.Select(static f => f.Key + "=" + f.Value))}");

			RedeemResult wrongCurrency = await Redeeming.WalletIfClientRefusedAsync(client, "AAAAA-BBBBB-CCCCC", Answer("""{"success":2,"detail":31}"""), "w1", CancellationToken.None);
			Check("wallet: wrong currency on this account - the next account gets a go", !wrongCurrency.Ok && wrongCurrency.WorthAnotherAccount && wrongCurrency.NotForThisAccount);
			RedeemResult dead = await Redeeming.WalletIfClientRefusedAsync(client, "AAAAA-BBBBB-CCCCC", Answer("""{"success":2,"detail":15}"""), "w1", CancellationToken.None);
			Check("wallet: already used - stops here, no other account spends an attempt on it", !dead.Ok && !dead.WorthAnotherAccount);
			RedeemResult thrown = await Redeeming.WalletIfClientRefusedAsync(client, "AAAAA-BBBBB-CCCCC", (_, _, _, _) => throw new HttpRequestException("boom"), "w1", CancellationToken.None);
			Check("wallet: the request failing outright - 'try later', no crash", !thrown.Ok && thrown.Wallet && (thrown.Detail == EPurchaseResultDetail.Timeout), $"{thrown.Detail}");

			// ── the wait before cards drop ──
			Check("drop wait: the default, nothing learned - the default", CardPace.DropWait(3, false) == 3f);
			Check("drop wait: the default, learned no wait - 0", CardPace.DropWait(3, true) == 0f);
			Check("drop wait: your own 2 hours - kept, learned or not", (CardPace.DropWait(2, true) == 2f) && (CardPace.DropWait(2, false) == 2f));
			Check("drop wait: your own 5 hours and 0 - kept", (CardPace.DropWait(5, true) == 5f) && (CardPace.DropWait(0, false) == 0f));
			Check("drop wait: a drop at 0.5h of a 3h wait proves it", CardFarmer.DropProvesNoWait(0.5f, 3));
			Check("drop wait: a drop at 2.5h doesn't - a restricted account drops from 2h", !CardFarmer.DropProvesNoWait(2.5f, 3) && !CardFarmer.DropProvesNoWait(2f, 3));
			Check("drop wait: with a 1h wait, only a drop before 1h proves it", CardFarmer.DropProvesNoWait(0.9f, 1) && !CardFarmer.DropProvesNoWait(1.2f, 1));
			Check("drop wait: no wait set - nothing to learn", !CardFarmer.DropProvesNoWait(0.1f, 0));

			static string CardPage(string? playtime, string? cards) => "<div class=\"profile_small_header_bg\"><span class=\"profile_small_header_location\">Badges</span></div>"
				+ (playtime == null ? "" : $"<div class=\"badge_title_stats_playtime\">{playtime}</div>")
				+ (cards == null ? "" : $"<span class=\"progress_info_bold\">{cards}</span>");
			TimeSpan fresh = TimeSpan.FromMinutes(3);
			Check("early drop: fresh counts, 0.6h on the page, 3 -> 2 cards - teaches no wait",
				CardFarmer.EarlyDropTeaches(3, fresh, CardPage("0.6 hrs on record", "2 card drops remaining"), 3));
			Check("early drop: the last card (1 -> 'No card drops remaining') - teaches too",
				CardFarmer.EarlyDropTeaches(1, fresh, CardPage("1.1 hrs on record", "No card drops remaining"), 3));
			Check("early drop: a card page with no cards line - never teaches (it read as 0 cards, a 'drop')",
				!CardFarmer.EarlyDropTeaches(1, fresh, CardPage("0.6 hrs on record", null), 3) && !CardFarmer.EarlyDropTeaches(1, fresh, CardPage("0.6 hrs on record", ""), 3)
				&& !CardFarmer.EarlyDropTeaches(1, fresh, CardPage("0.6 hrs on record", "Badge progress"), 3));
			Check("early drop: no playtime on the page, a page that isn't a profile page, no page - never teaches",
				!CardFarmer.EarlyDropTeaches(3, fresh, CardPage(null, "2 card drops remaining"), 3)
				&& !CardFarmer.EarlyDropTeaches(3, fresh, "<span class=\"progress_info_bold\">2 card drops remaining</span><div class=\"badge_title_stats_playtime\">0.5 hrs</div>", 3)
				&& !CardFarmer.EarlyDropTeaches(3, fresh, null, 3));
			Check("early drop: two cards gone at once, or more cards than before - never teaches",
				!CardFarmer.EarlyDropTeaches(4, fresh, CardPage("0.6 hrs on record", "2 card drops remaining"), 3)
				&& !CardFarmer.EarlyDropTeaches(1, fresh, CardPage("0.6 hrs on record", "2 card drops remaining"), 3));
			// The owner played it to its real 3 hours while the queue was reused from an hour ago, still saying 0.5h: the drop
			// at 3h must not read as early - neither the old counts nor the old hours count.
			Check("early drop: the owner played it to 3h on a queue an hour old - never teaches",
				!CardFarmer.EarlyDropTeaches(3, TimeSpan.FromHours(1), CardPage("3.0 hrs on record", "2 card drops remaining"), 3)
				&& !CardFarmer.EarlyDropTeaches(3, fresh, CardPage("3.0 hrs on record", "2 card drops remaining"), 3)
				&& !CardFarmer.EarlyDropTeaches(3, TimeSpan.FromHours(1), CardPage("0.6 hrs on record", "2 card drops remaining"), 3));
			Check("early drop: counts never read (no badge read yet) - never teaches",
				!CardFarmer.EarlyDropTeaches(3, TimeSpan.MaxValue, CardPage("0.6 hrs on record", "2 card drops remaining"), 3));
			Check("early drop: 2.0h on the page - not under the 2 hours a restricted account waits",
				!CardFarmer.EarlyDropTeaches(3, fresh, CardPage("2.0 hrs on record", "2 card drops remaining"), 3));

			string who = "wd-" + Guid.NewGuid().ToString("N")[..6];
			CardPace pace = new(who);
			Check("drop wait: a fresh account hasn't learned it", !pace.NoDropWait);
			bool first = pace.LearnNoDropWait(), second = pace.LearnNoDropWait();
			Check("drop wait: learned once - said the first time only", first && !second && pace.NoDropWait, $"{first} {second}");
			pace.Dropped(1, TimeSpan.FromMinutes(40), 1);
			CardPace again = new(who);
			Check("drop wait: kept across a restart, and a timed drop after doesn't lose it", again.NoDropWait && again.Learned && (again.Minutes == 40), $"{again.NoDropWait} {again.Minutes}");
			string file = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"cardpace-{who}.json");
			Check("drop wait: in the account's card pace file", File.Exists(file) && File.ReadAllText(file).Contains("\"NoDropWait\":true", StringComparison.Ordinal), File.Exists(file) ? File.ReadAllText(file) : "no file");

			string old = "wd-" + Guid.NewGuid().ToString("N")[..6];
			Directory.CreateDirectory(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state"));
			File.WriteAllText(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"cardpace-{old}.json"), """{"MinutesPerCard":45,"Drops":3}""");
			CardPace before = new(old);
			Check("drop wait: a file from 2.2.2 still reads - its pace kept, nothing learned yet", (before.Minutes == 45) && before.Learned && !before.NoDropWait && !before.NoteOutOfCards(true));

			// ── all cards done ──
			CardPace done = new("wd-" + Guid.NewGuid().ToString("N")[..6]);
			Check("all done: the first look ever finding nothing - not sent (it never ran out)", !done.NoteOutOfCards(true));
			Check("all done: then cards - nothing sent", !done.NoteOutOfCards(false) && !done.NoteOutOfCards(false));
			Check("all done: they run out - sent", done.NoteOutOfCards(true));
			Check("all done: every look after - not sent again", !done.NoteOutOfCards(true) && !done.NoteOutOfCards(true));
			string doneName = "wd-" + Guid.NewGuid().ToString("N")[..6];
			CardPace a = new(doneName);
			a.NoteOutOfCards(false);
			a.NoteOutOfCards(true);
			CardPace b = new(doneName);
			Check("all done: not sent again after a restart", !b.NoteOutOfCards(true));
			Check("all done: new cards, then out again - sent again", !b.NoteOutOfCards(false) && b.NoteOutOfCards(true));

			List<(GamerFarm.Topic Topic, string Source, string Text)> published = [];
			void Heard(GamerFarm.Topic t, string s, string x) => published.Add((t, s, x));
			GamerFarm.Log.Published += Heard;

			try {
				GamerFarm.Log.Reward(new Said("all cards farmed - no card drops left on this account"), "wd", topic: GamerFarm.Topic.Cards);
			} finally {
				GamerFarm.Log.Published -= Heard;
			}

			Check("all done: goes out under card drops - the chip that turns it off", published.Exists(static p => (p.Topic == GamerFarm.Topic.Cards) && (p.Source == "wd"))
				&& GamerFarm.Core.Notifier.Wanted(GamerFarm.Topic.Cards) == GamerFarm.Config.Live.Global.SendCardDrops);
		} finally {
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}
