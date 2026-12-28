using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>
/// The 1.8.2 checks for buying cards with billing details, purchases left for the owner's phone, the cheapest level first,
/// booster packs left alone, and selling a set instead of crafting it. Fakes only - nothing reaches Steam.
/// </summary>
static class BuySmartChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-buysmart-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		List<GamerFarm.Core.Bot> bots = [];

		GamerFarm.Core.Bot NewBot(GamerFarm.Config.BotConfig? cfg = null) {
			var b = new GamerFarm.Core.Bot("sm-" + Guid.NewGuid().ToString("N")[..8], cfg ?? new GamerFarm.Config.BotConfig { CraftBadges = true });
			bots.Add(b);
			return b;
		}

		GamerFarm.Modules.CardBuyer Buyer(GamerFarm.Core.Bot b, FakeCardMarket m) {
			GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
			return new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
		}

		GamerFarm.Modules.CardSet Set(uint app, string game, params string[] cards) =>
			new(app, game, [.. cards.Select(c => $"{app}-{c}")], cards.ToDictionary(c => $"{app}-{c}", static _ => 5));

		// app 100 "Started": 1 of 2 cards held, the other at 9; app 200 "Other": 1 of 2 held, the other at 4.
		FakeCardMarket Market() {
			var m = new FakeCardMarket();
			m.Sets[100] = Set(100, "Started", "A", "B");
			m.Held[100] = new() { ["100-A"] = 1 };
			m.Books["100-A"] = FakeCardMarket.B(9);
			m.Books["100-B"] = FakeCardMarket.B(9);
			return m;
		}

		GamerFarm.Core.MarketQuote Q(string hash, int lowest, int median, int sales) => new(hash, 20, lowest, median, sales, DateTime.UtcNow.Ticks);

		const string Placed = "{\"success\":1,\"buy_orderid\":\"5001\"}";
		const string Filled = "{\"success\":1,\"active\":0,\"purchased\":1,\"quantity\":\"1\",\"purchases\":[{\"price_total\":102}]}";
		const string Confirm = "{\"success\":22,\"need_confirmation\":true,\"confirmation\":{\"confirmation_id\":\"900\"}}";
		// Made-up billing details, shaped as /market/userbillinginfo gives them.
		const string Billed = "{\"wallet_info\":{\"wallet_currency\":20,\"wallet_balance\":\"1234\"},\"country_code\":\"CA\",\"require_billing_info\":true,\"confirmation_type\":2,"
			+ "\"billing_address\":{\"firstname\":\"Pat\",\"lastname\":\"Example\",\"address1\":\"1 Test Street\",\"address2\":\"\",\"city\":\"Testville\",\"state\":\"NL\",\"postcode\":\"A1A 1A1\"},"
			+ "\"billing_states\":{\"NL\":\"Newfoundland\"},\"tax_rate\":{\"tradefee_addtax\":true,\"tradefee_taxrate\":13}}";

		try {
			// ── billing details: sent as Steam's own market page sends them ──
			var billed = GamerFarm.Modules.CardMarket.ParseWallet(Billed)!;
			Check("billing: the wallet page's saved billing details are read - Steam wanting them is no block when they're there to send",
				billed is { NeedsBilling: true, Saved: { Complete: true, FirstName: "Pat", Country: "CA", HasStates: true } }
				&& (GamerFarm.Modules.BuyPlan.BlockOf(billed) == GamerFarm.Modules.BuyBlock.None), $"{billed}");
			var noneSaved = GamerFarm.Modules.CardMarket.ParseWallet("{\"wallet_info\":{\"wallet_currency\":20,\"wallet_balance\":\"1234\"},\"country_code\":\"CA\",\"require_billing_info\":true,\"confirmation_type\":2}")!;
			var noPostcode = GamerFarm.Modules.CardMarket.ParseWallet(Billed.Replace("A1A 1A1", "", StringComparison.Ordinal))!;
			var usShort = GamerFarm.Modules.CardMarket.ParseWallet(Billed.Replace("\"CA\"", "\"US\"", StringComparison.Ordinal).Replace("A1A 1A1", "1234", StringComparison.Ordinal))!;
			var notNeeded = GamerFarm.Modules.CardMarket.ParseWallet("{\"wallet_info\":{\"wallet_currency\":20,\"wallet_balance\":\"1234\"},\"require_billing_info\":false,\"confirmation_type\":2}")!;
			Check("billing: blocked only where Steam's page stops too - none saved, a field missing, a US postal code under 5 digits",
				(GamerFarm.Modules.BuyPlan.BlockOf(noneSaved) == GamerFarm.Modules.BuyBlock.Billing) && (GamerFarm.Modules.BuyPlan.BlockOf(noPostcode) == GamerFarm.Modules.BuyBlock.Billing)
				&& (GamerFarm.Modules.BuyPlan.BlockOf(usShort) == GamerFarm.Modules.BuyBlock.Billing) && (GamerFarm.Modules.BuyPlan.BlockOf(notNeeded) == GamerFarm.Modules.BuyBlock.None));
			var billingPlan = new GamerFarm.Modules.BuyPlan { Block = GamerFarm.Modules.BuyBlock.Billing };
			Check("billing: said plainly - none saved, buy one by hand once", billingPlan.Blocked.Contains("none are saved", StringComparison.Ordinal) && billingPlan.Blocked.Contains("by hand", StringComparison.Ordinal));
			Check("billing: never shown - the wallet written out says only \"billing details\"",
				!billed.ToString().Contains("Test Street", StringComparison.Ordinal) && !billed.ToString().Contains("Pat", StringComparison.Ordinal) && billed.ToString().Contains("billing details", StringComparison.Ordinal));
			Check("tax: the tax on Steam's fee worked out as Steam's page does - 13% on 1.00 is 0.02, nothing under 0.22's fee, none without a rate",
				(billed.FeeTaxRate == 13) && (billed.FeeTax(100) == 2) && (billed.FeeTax(9) == 0) && (billed.FeeTax(2) == 0) && (notNeeded.FeeTax(100) == 0),
				$"{billed.FeeTax(100)} {billed.FeeTax(9)}");

			var web = new FakeMarketWeb();
			web.Orders.Enqueue((Confirm, true));
			var market = new GamerFarm.Core.SteamCardMarket(NewBot(), web);
			var order = new GamerFarm.Modules.BuyOrder(730, "730-Card", 100, billed.FeeTax(100), billed);
			var waiting = await market.BuyAsync(order, null, CancellationToken.None);
			var form = web.Forms.Single();
			Check("billing: the order carries the saved details, the country, the tax and \"save my address\" - field for field as Steam's page",
				(form["first_name"] == "Pat") && (form["last_name"] == "Example") && (form["billing_address"] == "1 Test Street") && (form["billing_address_two"] == "")
				&& (form["billing_city"] == "Testville") && (form["billing_state"] == "NL") && (form["billing_postal_code"] == "A1A 1A1") && (form["billing_country"] == "CA")
				&& (form["price_total"] == "100") && (form["tradefee_tax"] == "2") && (form["quantity"] == "1") && (form["currency"] == "20") && (form["save_my_address"] == "1")
				&& (form["confirmation"] == "0"),
				string.Join(",", form.Keys));
			string[] privateSrc = [Src("src/GamerFarm/Core/SteamCardMarket.cs"), Src("src/GamerFarm/Modules/CardBuyer.cs"), Src("src/GamerFarm/Modules/SetSale.cs")];
			Check("billing: never logged - no log line touches the saved details or the order form",
				privateSrc.SelectMany(static s => s.Split('\n')).Where(static l => l.Contains("Log.", StringComparison.Ordinal))
					.All(static l => !l.Contains("Saved", StringComparison.Ordinal) && !l.Contains("Billing", StringComparison.Ordinal) && !l.Contains("OrderForm", StringComparison.Ordinal) && !l.Contains("form[", StringComparison.Ordinal)));

			// ── the owner's phone: no authenticator here ──
			Check("phone: no authenticator here - left waiting for the owner's phone, counted at its price with the tax, nothing accepted or denied",
				(waiting is { Result: GamerFarm.Modules.BuyResult.Waiting, Paid: 102, Confirm: "900", Order: null }) && web.Calls.SequenceEqual(["order:0"]),
				$"{waiting} {string.Join(",", web.Calls)}");
			var again = new FakeMarketWeb();
			again.Orders.Enqueue((Placed, true));
			again.Statuses.Enqueue(Filled);
			List<string> noted = [];
			var resumed = await new GamerFarm.Core.SteamCardMarket(NewBot(), again).ResumeAsync(order, "900", noted.Add, CancellationToken.None);
			Check("phone: confirmed, the same order goes again with the confirmation - placed, noted, asked about, bought",
				(resumed is { Result: GamerFarm.Modules.BuyResult.Bought, Paid: 102, Order: "5001" }) && noted.SequenceEqual(["5001"]) && (again.Forms.Single()["confirmation"] == "900")
				&& (again.Forms.Single()["first_name"] == "Pat"),
				$"{resumed} {string.Join(",", again.Calls)}");
			var stillWeb = new FakeMarketWeb();
			stillWeb.Orders.Enqueue((Confirm, true));
			var still = await new GamerFarm.Core.SteamCardMarket(NewBot(), stillWeb).ResumeAsync(order, "900", null, CancellationToken.None);
			var noWeb = new FakeMarketWeb();
			noWeb.Orders.Enqueue(("{\"success\":2,\"message\":\"not confirmed\"}", true));
			var declined = await new GamerFarm.Core.SteamCardMarket(NewBot(), noWeb).ResumeAsync(order, "900", null, CancellationToken.None);
			var lostWeb = new FakeMarketWeb();
			lostWeb.Orders.Enqueue((null, false));
			var lost = await new GamerFarm.Core.SteamCardMarket(NewBot(), lostWeb).ResumeAsync(order, "900", null, CancellationToken.None);
			Check("phone: not confirmed yet is still waiting; turned down is nothing bought; never sent is still waiting",
				(still is { Result: GamerFarm.Modules.BuyResult.Waiting, Confirm: "900" }) && (declined is { Result: GamerFarm.Modules.BuyResult.Refused, Paid: 0 })
				&& (lost is { Result: GamerFarm.Modules.BuyResult.Waiting, Confirm: "900" }),
				$"{still} {declined} {lost}");

			// The module: counted, kept with its confirmation, sent again at the next look.
			var phoneBot = NewBot();
			var phoneMarket = Market();
			phoneMarket.Answer = GamerFarm.Modules.BuyResult.Waiting;
			var phoneBuyer = Buyer(phoneBot, phoneMarket);
			var first = await phoneBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var onPhone = phoneBuyer.Ledger.OnPhone;
			Check("phone: the purchase is counted against the limits, kept with its confirmation, and said - one line for the set",
				(first.Waiting.Count == 1) && (onPhone.Count == 1) && onPhone[0] is { Pending: true, Confirm: "c1", Cents: 9, Order: null }
				&& (phoneBuyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-1)) == 9) && first.Problem.Contains("Steam app", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/CardBuyer.cs").Contains(": new Said(\"confirm the card purchase in the Steam app · {0} card(s) for {1}\", onPhone, step.Game), Bot.Name);", StringComparison.Ordinal),
				first.Problem + " " + string.Join(" | ", phoneBuyer.Ledger.All));
			var second = await phoneBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("phone: not confirmed yet - sent again with its confirmation, and nothing new is bought meanwhile",
				phoneMarket.Resumed.SequenceEqual([("100-B", "c1")]) && (phoneMarket.Bought.Count == 1) && (second.Plan == null)
				&& second.Problem.Contains("waiting to be confirmed", StringComparison.Ordinal),
				second.Problem + " " + string.Join(",", phoneMarket.Resumed));
			phoneMarket.ResumeAnswers.Enqueue(new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Bought, 9, "", "o1"));
			phoneMarket.Held[100]["100-B"] = 1;   // in the inventory now
			var third = await phoneBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var settled = phoneBuyer.Ledger.All.Single();
			Check("phone: confirmed - bought at the next look, settled at what it paid, and said",
				(third.Confirmed == 1) && settled is { Pending: false, Cents: 9, Order: "o1", Confirm: null } && (phoneBuyer.Ledger.OnPhone.Count == 0)
				&& Commands.BuySaid(phoneBot, GamerFarm.Modules.CardBuyer.Mode.Now, third).Any(static l => l.Contains("confirmed in the Steam app - bought", StringComparison.Ordinal)),
				string.Join(" | ", phoneBuyer.Ledger.All));

			var noBot = NewBot();
			var noMarket = Market();
			noMarket.Answer = GamerFarm.Modules.BuyResult.Waiting;
			var noBuyer = Buyer(noBot, noMarket);
			await noBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			noMarket.ResumeAnswers.Enqueue(new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Refused, 0, "not confirmed"));
			noMarket.Answer = GamerFarm.Modules.BuyResult.Refused;
			await noBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("phone: turned down on the phone - the money is free again, nothing counted",
				(noBuyer.Ledger.All.Count == 0) && (noBuyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-7)) == 0), string.Join(" | ", noBuyer.Ledger.All));

			var oldBot = NewBot();
			var oldMarket = Market();
			var oldBuyer = Buyer(oldBot, oldMarket);
			oldBuyer.Ledger.Add(new(DateTime.UtcNow.AddHours(-25), 9, 20, 100, "100-B", Pending: true, Key: "old", Confirm: "c9"));
			await oldBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("phone: still waiting after a day - let go: never sent again, the money free, and buying carries on",
				(oldMarket.Resumed.Count == 0) && !oldBuyer.Ledger.All.Any(static e => e.Key == "old") && (oldMarket.Bought.Count == 1),
				string.Join(" | ", oldBuyer.Ledger.All));

			var twoBot = NewBot();
			var twoMarket = Market();
			twoMarket.Sets[200] = Set(200, "Other", "A", "B");
			twoMarket.Held[200] = new() { ["200-A"] = 1 };
			twoMarket.Books["200-B"] = FakeCardMarket.B(4);
			twoMarket.Answer = GamerFarm.Modules.BuyResult.Waiting;
			var two = await Buyer(twoBot, twoMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("phone: one set waiting on the phone at a time - the next set isn't started",
				twoMarket.Bought.Select(static b => b.Hash).SequenceEqual(["200-B"]) && (two.Waiting.Count == 1), string.Join(",", twoMarket.Bought));
			string buyerSrc = Src("src/GamerFarm/Modules/CardBuyer.cs");
			Check("phone: with buying off or outside its day, a purchase waiting too long is still let go; with the authenticator here it confirms exactly its own",
				buyerSrc.Contains("if (buying || (Ledger.OpenOrders.Count > 0) || (Ledger.OnPhone.Count > 0) || (Ledger.Unplaced.Count > 0)\n\t\t\t\t\t|| Ledger.All.Any(static e => e is { Pack: true, Pending: false, Opened: false })) {", StringComparison.Ordinal)
				&& buyerSrc.Contains("await SweepLockedAsync(ct, resume: false).ConfigureAwait(false);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/SteamCardMarket.cs").Contains("(i.Type == MarketPurchase) && (i.CreatorId == creatorId)", StringComparison.Ordinal));

			var taxBot = NewBot();
			var taxMarket = Market();
			taxMarket.Books["100-B"] = FakeCardMarket.B(100);
			taxMarket.Wallet = billed with { Balance = 1000 };
			var taxBuyer = Buyer(taxBot, taxMarket);
			await taxBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("tax: the tax on the fee is sent with the order and counted against the limits",
				(taxMarket.Orders.Single() is { Price: 100, Tax: 2 }) && (taxMarket.Orders.Single().Wallet.Saved?.FirstName == "Pat")
				&& (taxBuyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-1)) == 102),
				string.Join(" | ", taxBuyer.Ledger.All));

			var bkKeep = typeof(GamerFarm.Core.Backup).GetMethod("KeepOwnApprovals", BindingFlags.NonPublic | BindingFlags.Static)!;
			string bkHere = Path.Combine(root, "config", "state", "buy-phone.json");
			Directory.CreateDirectory(Path.GetDirectoryName(bkHere)!);
			File.WriteAllText(bkHere, "{\"Ok\":true,\"Entries\":[]}");
			byte[] bkCame = System.Text.Encoding.UTF8.GetBytes("{\"Ok\":true,\"Entries\":[{\"At\":\"2026-10-17T10:00:00Z\",\"Cents\":9,\"Currency\":20,\"App\":5,\"Card\":\"5-a\",\"Pending\":true,\"Confirm\":\"c1\"}],\"Sold\":[{\"At\":\"2026-10-17T10:00:00Z\",\"App\":7}]}");
			var bkMerged = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.Nodes.JsonObject>((byte[]) bkKeep.Invoke(null, ["state/buy-phone.json", bkCame, bkHere])!)!;
			var bkEntry = bkMerged["Entries"]!.AsArray().Single()!;
			Check("backup: a purchase waiting on the phone comes back counted but is never sent again from a backup; sets sold come back",
				(bkEntry["Pending"]!.GetValue<bool>() == true) && (bkEntry["Confirm"] == null) && (bkEntry["Cents"]!.GetValue<long>() == 9)
				&& (bkMerged["Sold"]!.AsArray().Single()!["App"]!.GetValue<uint>() == 7), bkMerged.ToJsonString());

			// ── the cheapest level first ──
			var rankMarket = new FakeCardMarket();
			rankMarket.Sets[100] = Set(100, "Started", "A", "B", "C", "D", "E");
			rankMarket.Held[100] = new() { ["100-A"] = 1, ["100-B"] = 1, ["100-C"] = 1, ["100-D"] = 1 };
			rankMarket.Books["100-E"] = FakeCardMarket.B(200);
			rankMarket.Cheapest.Add(600);
			rankMarket.Sets[600] = Set(600, "Cheap Set", "X", "Y", "Z");
			rankMarket.Books["600-X"] = FakeCardMarket.B(13);
			rankMarket.Books["600-Y"] = FakeCardMarket.B(13);
			rankMarket.Books["600-Z"] = FakeCardMarket.B(14);
			var rankCfg = new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5, BuyWeeklyLimit = 10, BuyMaxLevelPrice = 5 };   // a level up to 5.00: the order, not the most to pay
			var ranked = await GamerFarm.Modules.BuyPlan.MakeAsync(rankCfg, rankMarket, GamerFarm.Modules.SwapCost.None, GamerFarm.Modules.BuyLedger.Of("sm-rank"), null, DateTime.UtcNow, CancellationToken.None);
			Check("cheapest level first: a whole new set for 0.40 goes before a started badge whose one missing card costs 2.00",
				ranked.Steps.Select(static s => s.App).SequenceEqual([600u, 100u]) && (ranked.Steps[0].Cost == 40) && (ranked.Steps[0].XpPerUnit == 250) && (ranked.Steps[1].XpPerUnit == 50),
				string.Join(" | ", ranked.Steps.Select(static s => $"{s.App}:{s.Cost}")));
			var rankBot = NewBot(rankCfg);
			List<string> rankSaid = Commands.BuySaid(rankBot, GamerFarm.Modules.CardBuyer.Mode.Preview, new GamerFarm.Modules.CardBuyer.Result { Plan = ranked });
			int cheapAt = rankSaid.FindIndex(static l => l.Contains("a full set of Cheap Set", StringComparison.Ordinal));
			int startedAt = rankSaid.FindIndex(static l => l.Contains("cards for Started", StringComparison.Ordinal));
			var rankNums = GamerFarm.Core.SwitchPreview.Buy(ranked, rankCfg, true, "");
			Check("cheapest level first: the preview is in the same order, with about how much XP per 1.00",
				(cheapAt >= 0) && (startedAt > cheapAt) && rankSaid[cheapAt].Contains("about 250 XP per 1.00", StringComparison.Ordinal)
				&& (rankNums.Sets[0].Game == "Cheap Set") && (rankNums.Sets[0].XpPerUnit == 250),
				string.Join(" / ", rankSaid));

			// ── booster packs: games automatic is working on are left to the packs ──
			var packs = GamerFarm.Modules.BoosterPick.Busy(GamerFarm.Modules.BoosterPick.Auto, [new GamerFarm.Modules.BoosterPick.OwnPack(100, "Started", 0, 0, DateTime.UtcNow)], 600);
			Check("booster packs: busy with a game whose pack it makes now and every pack still to open - only when making them is automatic",
				packs.Contains(100u) && packs.Contains(600u) && (packs.Count == 2)
				&& (GamerFarm.Modules.BoosterPick.Busy(GamerFarm.Modules.BoosterPick.Pick, [new GamerFarm.Modules.BoosterPick.OwnPack(100, "Started", 0, 0, DateTime.UtcNow)], 600).Count == 0));
			var packPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(rankCfg, rankMarket, GamerFarm.Modules.SwapCost.None, GamerFarm.Modules.BuyLedger.Of("sm-packs"), null, DateTime.UtcNow, CancellationToken.None,
				boosting: [100u]);
			Check("booster packs: buying leaves those games to the packs, and says so",
				packPlan.Steps.All(static s => s.App != 100) && packPlan.Steps.Any(static s => s.App == 600) && packPlan.Notes.Any(static n => n.Contains("booster packs are working on it", StringComparison.Ordinal))
				&& Src("src/GamerFarm/Modules/CardBuyer.cs").Contains("boosting: Boosting()", StringComparison.Ordinal),
				string.Join("; ", packPlan.Notes));
			var soldLedger = GamerFarm.Modules.BuyLedger.Of("sm-sold");
			soldLedger.AddSold(new GamerFarm.Modules.BuyLedger.SoldSet(DateTime.UtcNow, 100));
			var soldPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(rankCfg, rankMarket, GamerFarm.Modules.SwapCost.None, soldLedger, null, DateTime.UtcNow, CancellationToken.None);
			Check("sold instead of crafted: the game's cards aren't bought back for a month",
				soldPlan.Steps.All(static s => s.App != 100) && soldPlan.Notes.Any(static n => n.Contains("just sold", StringComparison.Ordinal))
				&& (GamerFarm.Modules.SetSale.NotBoughtFor == TimeSpan.FromDays(30)), string.Join("; ", soldPlan.Notes));

			// ── smart levelling: sell the set instead of crafting it ──
			List<(string, GamerFarm.Core.MarketQuote?)> arcane = [
				("603750-Heart (Arcane Raise)", Q("603750-Heart (Arcane Raise)", 197, 198, 211)),
				("603750-Ribbon (Arcane Raise)", Q("603750-Ribbon (Arcane Raise)", 127, 135, 186)),
				("603750-Shield (Arcane Raise)", Q("603750-Shield (Arcane Raise)", 85, 90, 183)),
				("603750-Rose (Arcane Raise)", Q("603750-Rose (Arcane Raise)", 96, 93, 212)),
				("603750-Skull (Arcane Raise)", Q("603750-Skull (Arcane Raise)", 72, 76, 196))];
			var sell = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, arcane, Enumerable.Repeat(40L, 6), 50);
			Check("sell or craft: a set worth about 5 after Steam's fee, levels at 0.40 - sold, about 12 levels instead of 1",
				sell is { Sell: true, Levels: 6 } && (sell.About >= 10) && (sell.Proceeds is > 450 and < 520) && (sell.Prices.Count == 5)
				&& sell.Prices.All(static p => (p.Buyer == p.Lowest - 1) || (p.Buyer >= p.Lowest)) && sell.Why.Contains("buys about", StringComparison.Ordinal),
				$"{sell.Proceeds} {sell.Levels} {sell.About} {sell.Why}");
			var dear = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, arcane, [600L], 50);
			var oneTight = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, arcane, [sell.Proceeds - 10], 50);
			var oneRoomy = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, arcane, [sell.Proceeds / 2], 50);
			var none = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, arcane, [], 50);
			Check("sell or craft: crafted unless selling clearly wins - 0 levels, or 1 with little left over, is crafted; 1 with a quarter left over is sold",
				!dear.Sell && (dear.Levels == 0) && !oneTight.Sell && (oneTight.Levels == 1) && oneRoomy.Sell && (oneRoomy.Levels == 1) && !none.Sell,
				$"{dear.Why} / {oneTight.Why} / {oneRoomy.Why} / {none.Why}");
			List<(string, GamerFarm.Core.MarketQuote?)> slow = [.. arcane.Take(4), ("603750-Skull (Arcane Raise)", Q("603750-Skull (Arcane Raise)", 72, 76, 3))];
			List<(string, GamerFarm.Core.MarketQuote?)> silent = [.. arcane.Take(4), ("603750-Skull (Arcane Raise)", null)];
			var slowSet = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, slow, Enumerable.Repeat(40L, 6), 50);
			var silentSet = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, silent, Enumerable.Repeat(40L, 6), 50);
			var slowSmall = GamerFarm.Modules.SetSale.Decide(603750, "Arcane Raise", 20, slow, [400L], 50);
			Check("sell or craft: a card that hardly sold in the last day - a set worth 6 levels waits (neither sold nor crafted), one worth 1 level at most is crafted; no price at all - not sure",
				slowSet is { Sell: false, Hold: true, Unsure: false, Levels: 6 } && slowSet.Why.Contains("sold only 3", StringComparison.Ordinal)
				&& slowSmall is { Sell: false, Hold: false, Unsure: false } && slowSmall.Why.Contains("sold only 3", StringComparison.Ordinal)
				&& silentSet is { Sell: false, Unsure: true } && silentSet.Why.Contains("no market price", StringComparison.Ordinal),
				$"{slowSet.Why} / {slowSmall.Why} / {silentSet.Why}");
			Check("sell or craft: 1.8.2 - every finished set is weighed: a normal one, a foil one (one level), a game's several together",
				GamerFarm.Modules.SetSale.Considered(1, 1) && GamerFarm.Modules.SetSale.Considered(0, 1) && GamerFarm.Modules.SetSale.Considered(0, 2) && !GamerFarm.Modules.SetSale.Considered(1, 2)
				&& Src("src/GamerFarm/Modules/BadgeCraft.Sell.cs").Contains("ready.Where(c => SetSale.Considered(c.Border, c.Levels) && !keep.Contains(c.AppId))", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Modules/BadgeCraft.cs").Contains("ready = await SellInsteadAsync(ready, inventory, ct).ConfigureAwait(false);", StringComparison.Ordinal));
			Check("sell or craft: only with the setting and buying cards on - it's on by default but does nothing while buying is off",
				new GamerFarm.Config.BotConfig().SellSetsForLevels
				&& !GamerFarm.Modules.SetSale.Applies(new GamerFarm.Config.BotConfig { CraftBadges = true }, buying: false)
				&& GamerFarm.Modules.SetSale.Applies(new GamerFarm.Config.BotConfig { CraftBadges = true }, buying: true)
				&& !GamerFarm.Modules.SetSale.Applies(new GamerFarm.Config.BotConfig { CraftBadges = true, SellSetsForLevels = false }, buying: true)
				&& Src("src/GamerFarm/Modules/BadgeCraft.Sell.cs").Contains("SetSale.Applies(Bot.Cfg, CardBuyer.On(Bot))", StringComparison.Ordinal));
			var sellDef = GamerFarm.Config.Settings.FindBot("SellSetsForLevels");
			Check("sell or craft: its setting is with badge crafting, explained with an example",
				sellDef is { Section: GamerFarm.Config.Settings.SecBadges, Advanced: true, ShowWhen: "CraftBadges=true" } && sellDef.Tooltip.Contains("Buy missing cards", StringComparison.Ordinal)
				&& sellDef.Tooltip.Contains("For example", StringComparison.Ordinal) && sellDef.Tooltip.Contains("Foil sets and foil cards are weighed the same way", StringComparison.Ordinal));

			var offers = GamerFarm.Modules.SetSale.Offers(sell, arcane.ToDictionary(static a => a.Item1, static _ => new List<ulong> { 11 }));
			var short1 = GamerFarm.Modules.SetSale.Offers(sell, arcane.Skip(1).ToDictionary(static a => a.Item1, static _ => new List<ulong> { 11 }));
			Check("listing: one copy of each card at the price it was weighed at - none when a card isn't there to list",
				(offers?.Count == 5) && offers.All(o => sell.Prices.Any(p => (p.Hash == o.Hash) && (p.Buyer == o.BuyerCents) && (p.Receive == o.YouGetCents))) && (short1 == null));
			var weighedOffer = new GamerFarm.Core.Seller.Offer(1, "g", "c", 100, 110, 100, "1-c");
			Check("listing: never for more than a tenth less than it was weighed at - and over the price limit is fine on this path",
				GamerFarm.Modules.SetSale.StillPays(weighedOffer, weighedOffer with { YouGetCents = 90 }) && !GamerFarm.Modules.SetSale.StillPays(weighedOffer, weighedOffer with { YouGetCents = 89 })
				&& Src("src/GamerFarm/Modules/SetSale.cs").Contains("Seller.RepriceAsync(offer, verdict.Currency, 3, dump, null, null, token", StringComparison.Ordinal));

			// The preview: a set it would sell instead of crafting.
			var showBot = NewBot(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 5 });
			var showMarket = new FakeCardMarket { Wallet = new(0, 20, false, 0) };   // an empty wallet: what the set brings in buys the cheapest levels
			showMarket.Sets[700] = Set(700, "Seven", "A", "B", "C");
			showMarket.Held[700] = new() { ["700-A"] = 1, ["700-B"] = 1, ["700-C"] = 1 };
			foreach (string c in showMarket.Sets[700].Cards) { showMarket.Quotes[c] = Q(c, 150, 150, 50); }
			showMarket.Cheapest.Add(600);
			showMarket.Sets[600] = Set(600, "Cheap Set", "X", "Y", "Z");
			foreach (string c in showMarket.Sets[600].Cards) { showMarket.Books[c] = FakeCardMarket.B(13); }
			var shown = await new GamerFarm.Modules.CardBuyer(showBot, showMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Preview, CancellationToken.None);
			List<string> shownSaid = Commands.BuySaid(showBot, GamerFarm.Modules.CardBuyer.Mode.Preview, shown);
			var shownNums = GamerFarm.Core.SwitchPreview.Buy(shown.Plan, showBot.Cfg, true, "");
			Check("preview: a whole set worth more sold is shown, with what it brings in and about how many levels it buys - nothing listed",
				(shown.Plan?.Sales.SingleOrDefault() is { Sell: true, App: 700 }) && shownSaid.Any(static l => l.Contains("would sell the Seven set instead of crafting it", StringComparison.Ordinal))
				&& (shownNums.Sells?.SingleOrDefault()?.Game == "Seven") && (showMarket.Bought.Count == 0)
				&& Src("src/GamerFarm/wwwroot/app.js").Contains("d.Sells.map(", StringComparison.Ordinal),
				string.Join(" / ", shownSaid));
		} finally {
			foreach (var b in bots) {
				await b.DisposeAsync();
			}

			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);

			TestTemp.Gone(root);   // tried again while a late write lets go (slow Macs)
		}
	}
}

/// <summary>
/// Sell-instead-of-craft as it ran on the owner's account: buying cards turned on through 'buy on' and read back after a
/// restart, a robot (no human mode), two finished sets - one worth selling, one not - and Steam refusing a second
/// inventory read a second after the first. Then every case it can't decide, each said in the log.
/// </summary>
static class CraftSellChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-craftsell-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		List<GamerFarm.Core.Bot> bots = [];
		const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
		Type craftT = typeof(GamerFarm.Modules.BadgeCraft).GetNestedType("Craftable", BindingFlags.NonPublic)!;
		string[] arcaneCards = ["Heart", "Ribbon", "Shield", "Rose", "Skull"];
		int[] arcaneLowest = [197, 127, 85, 96, 72];
		string[] sboxCards = ["Box", "Hammer", "Wrench"];

		string A(string card) => $"603750-{card} (Arcane Raise)";
		string S(string card) => $"590830-{card}";
		GamerFarm.Core.MarketQuote Q(string hash, int lowest, int sales = 150) => new(hash, 20, lowest, lowest + 2, sales, DateTime.UtcNow.Ticks);

		// The account as it was: buying turned on through its preview ('buy on new'), then gamer.farm restarted.
		GamerFarm.Core.Bot NewAccount() {
			var b = new GamerFarm.Core.Bot("new" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig {
				CraftBadges = true, SellSetsForLevels = true, BuyFullSets = true, LegitMode = false, BuyDailyLimit = 1.5f
			});
			bots.Add(b);
			GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
			GamerFarm.Modules.BuyLedger.ForgetLoaded();   // the restart: the go-ahead is read back from its file
			return b;
		}

		// Both sets on the market, priced: Arcane Raise about 5.00 after the fee, s&box about 0.45; three cheap new sets at 0.40.
		FakeCardMarket Market() {
			var m = new FakeCardMarket { CardsFail = true, Wallet = new(0, 20, false, 0) };   // an empty wallet: the money from a set sold buys the cheapest levels
			m.Sets[603750] = new(603750, "- Arcane Raise -", [.. arcaneCards.Select(A).Order(StringComparer.Ordinal)], arcaneCards.ToDictionary(A, static _ => 150));
			m.Sets[590830] = new(590830, "s&box", [.. sboxCards.Select(S).Order(StringComparer.Ordinal)], sboxCards.ToDictionary(S, static _ => 15));

			for (int i = 0; i < arcaneCards.Length; i++) {
				m.Quotes[A(arcaneCards[i])] = Q(A(arcaneCards[i]), arcaneLowest[i]);
			}

			foreach (string c in sboxCards) {
				m.Quotes[S(c)] = Q(S(c), 18);
			}

			foreach (uint app in new uint[] { 600, 601, 602 }) {
				m.Cheapest.Add(app);
				m.Sets[app] = new(app, $"Cheap {app}", [$"{app}-X", $"{app}-Y", $"{app}-Z"], new Dictionary<string, int> { [$"{app}-X"] = 5, [$"{app}-Y"] = 5, [$"{app}-Z"] = 5 });
				m.Books[$"{app}-X"] = FakeCardMarket.B(13);
				m.Books[$"{app}-Y"] = FakeCardMarket.B(13);
				m.Books[$"{app}-Z"] = FakeCardMarket.B(14);
			}

			return m;
		}

		// The inventory badge crafting read: one of each card of both sets.
		async Task<GamerFarm.Core.InventoryContents> Inventory() {
			List<string> assets = [], descriptions = [];
			int n = 0;

			void Card(string hash, uint app, string game) {
				n++;
				assets.Add($"{{\"assetid\":\"{1000 + n}\",\"classid\":\"{n}\",\"instanceid\":\"0\",\"amount\":\"1\"}}");
				descriptions.Add($"{{\"classid\":\"{n}\",\"instanceid\":\"0\",\"type\":\"{game} Trading Card\",\"marketable\":1,\"market_fee_app\":\"{app}\",\"market_hash_name\":\"{hash}\"}}");
			}

			foreach (string c in arcaneCards) { Card(A(c), 603750, "- Arcane Raise -"); }
			foreach (string c in sboxCards) { Card(S(c), 590830, "s&box"); }

			string json = $"{{\"success\":1,\"assets\":[{string.Join(",", assets)}],\"descriptions\":[{string.Join(",", descriptions)}],\"more_items\":0}}";
			return (await GamerFarm.Core.Inventory.ReadAsync((_, _) => Task.FromResult<string?>(json), 1, 753, "6", CancellationToken.None))!;
		}

		// The sweep's own step, as it runs before crafting: the sets left to craft, and the sets it listed.
		async Task<(List<uint> Crafted, List<uint> Listed, bool More)> SellInstead(GamerFarm.Core.Bot b, GamerFarm.Core.InventoryContents inventory) {
			var craft = new GamerFarm.Modules.BadgeCraft(b);
			List<uint> listed = [];
			typeof(GamerFarm.Modules.BadgeCraft).GetField("_listSet", Inst)!.SetValue(craft,
				(Func<GamerFarm.Core.Bot, GamerFarm.Modules.SetSale.Verdict, GamerFarm.Core.InventoryContents, CancellationToken, Task<int>>) ((_, v, _, _) => {
					listed.Add(v.App);
					return Task.FromResult(v.Prices.Count);
				}));
			var ready = (IList) Activator.CreateInstance(typeof(List<>).MakeGenericType(craftT))!;
			ready.Add(Activator.CreateInstance(craftT, [603750u, 1, 0, 1])!);
			ready.Add(Activator.CreateInstance(craftT, [590830u, 1, 0, 1])!);
			var task = (Task) typeof(GamerFarm.Modules.BadgeCraft).GetMethod("SellInsteadAsync", Inst)!.Invoke(craft, [ready, inventory, CancellationToken.None])!;
			await task;
			var left = (IList) task.GetType().GetProperty("Result")!.GetValue(task)!;
			bool more = (bool) typeof(GamerFarm.Modules.BadgeCraft).GetField("_moreToCraft", Inst)!.GetValue(craft)!;
			return ([.. left.Cast<object>().Select(c => (uint) craftT.GetProperty("AppId")!.GetValue(c)!)], listed, more);
		}

		List<string> Said(GamerFarm.Core.Bot b, long since) =>
			[.. GamerFarm.Log.Recent(500).Where(e => (e.Seq > since) && (e.Source == b.Name)).Select(static e => $"{e.Level} {e.Said.ToEnglish()}")];
		long Mark() => GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;

		try {
			var inventory = await Inventory();

			// ── the live state: buying approved and read back after a restart, a robot, two sets, Steam refusing a second inventory read ──
			var live = NewAccount();
			var liveMarket = Market();
			live.AddModule(new GamerFarm.Modules.CardBuyer(live, liveMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock));
			Check("sell instead: buying turned on through 'buy on' is still on after a restart - read back from its own list",
				GamerFarm.Modules.CardBuyer.On(live) && live.Cfg.BuyCards && !live.Cfg.LegitMode
				&& File.ReadAllText(Path.Combine(root, "config", "state", $"buy-{live.Name}.json")).Contains("\"Ok\":true", StringComparison.Ordinal));

			// What went wrong live: the plan read the inventory again a second after the craft had - Steam said "duplicate" - and
			// every set came back with no word, so both were crafted and nothing was said.
			var old = await GamerFarm.Core.BotManager.ModuleOf<GamerFarm.Modules.CardBuyer>(live)!.WeighSalesAsync([603750u, 590830u], CancellationToken.None);
			Check("sell instead: an inventory Steam won't read a second time is said as 'couldn't price its cards' for each set, never no word at all",
				(old.Count == 2) && old.All(static v => v is { Unsure: true, Sell: false } && (v.Why == "couldn't price its cards")) && (liveMarket.CardsReads == 1),
				string.Join(" | ", old.Select(static v => v.Why)));

			long at = Mark();
			(List<uint> crafted, List<uint> listed, _) = await SellInstead(live, inventory);
			List<string> lines = Said(live, at);
			Check("sell instead: the live state - the valuable set (Arcane Raise) is sold, s&box is crafted",
				crafted.SequenceEqual([590830u]) && listed.SequenceEqual([603750u]) && GamerFarm.Modules.BuyLedger.Of(live.Name).SoldSince(DateTime.UtcNow.AddMinutes(-5)).Contains(603750u),
				$"crafted {string.Join(",", crafted)} listed {string.Join(",", listed)} / {string.Join(" / ", lines)}");
			Check("sell instead: weighed on the inventory crafting just read - not read a second time (Steam refuses that as a duplicate)",
				(liveMarket.CardsReads == 1) && Src("src/GamerFarm/Modules/SetSale.Choose.cs").Contains("buyer.WeighSalesAsync([.. now.Select(i => ready[i])], ct, inventory, note: !preview)", StringComparison.Ordinal),
				$"{liveMarket.CardsReads}");
			Check("sell instead: each set gets an INFO line - sold, with what it buys; crafted, with why",
				lines.Any(static l => l.StartsWith("INFO selling the - Arcane Raise - set instead of crafting: ", StringComparison.Ordinal) && l.Contains(" buys about ", StringComparison.Ordinal))
				&& lines.Any(static l => l.StartsWith("INFO s&box: crafted · set worth ", StringComparison.Ordinal) && l.Contains(" buys only 1 level", StringComparison.Ordinal)),
				string.Join(" / ", lines));

			// ── 'craft preview': the same word, and nothing done ──
			var look = NewAccount();
			var lookMarket = Market();
			look.AddModule(new GamerFarm.Modules.CardBuyer(look, lookMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock));
			var picks = await GamerFarm.Modules.SetSale.ChooseAsync(look, [new(603750, 0, 1), new(590830, 0, 1)], inventory, CancellationToken.None);
			string preview = Commands.CraftPreviewSaid(look.Name, picks);
			Check("craft preview: each set with craft or sell and why - 'sell - 4.xx buys about N levels', 'craft - set worth 0.xx buys only 1 level'",
				System.Text.RegularExpressions.Regex.IsMatch(preview, @": - Arcane Raise -: sell - \d+\.\d\d CAD buys about \d+ levels")
				&& System.Text.RegularExpressions.Regex.IsMatch(preview, @": s&box: craft - set worth 0\.\d\d CAD buys only 1 level")
				&& preview.Contains("nothing was crafted or listed", StringComparison.Ordinal),
				preview);
			Check("craft preview: reads only - nothing listed, bought or written down as sold",
				(lookMarket.Bought.Count == 0) && (GamerFarm.Modules.BuyLedger.Of(look.Name).SoldSince(DateTime.MinValue).Count == 0)
				&& (Commands.CraftPreviewSaid("x", []) == "x: no finished sets to craft."));

			// ── can't decide, and a card known to be worth more than the price limit: not crafted, the next look weighs it again ──
			var unsure = NewAccount();
			var unsureMarket = Market();
			foreach (string c in arcaneCards.Skip(1)) { unsureMarket.Quotes[A(c)] = null; }   // the market stops answering after the first card
			foreach (string c in sboxCards) { unsureMarket.Quotes[S(c)] = null; }
			unsure.AddModule(new GamerFarm.Modules.CardBuyer(unsure, unsureMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock));
			// s&box's cards are known to be worth little (a price kept from before): crafted when not sure.
			typeof(GamerFarm.Core.MarketQuotes).GetMethod("Keep", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [Q(S("Box"), 18)]);
			at = Mark();
			(crafted, listed, bool more) = await SellInstead(unsure, inventory);
			lines = Said(unsure, at);
			Check("can't decide: a set with a card known to be worth more than \"Never touch items worth more than\" waits for the next look - not crafted, not sold",
				crafted.SequenceEqual([590830u]) && (listed.Count == 0) && more
				&& lines.Any(static l => l.StartsWith("INFO - Arcane Raise -: not crafted yet · no market price for ", StringComparison.Ordinal) && l.EndsWith("a card is worth 1.97 CAD", StringComparison.Ordinal)),
				string.Join(" / ", lines));
			Check("can't decide: a set with nothing known to be worth much is crafted as before - and the log says why",
				lines.Any(static l => l.StartsWith("INFO s&box: crafted · no market price for ", StringComparison.Ordinal)), string.Join(" / ", lines));

			// The wallet not answering: nothing priced at all - a price kept from before still says the set is worth something.
			var blind = NewAccount();
			var blindMarket = Market();
			blindMarket.Wallet = null;
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(blind, SteamKit2.ECurrencyCode.CAD);
			typeof(GamerFarm.Core.MarketQuotes).GetMethod("Keep", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [Q(A("Heart"), 197)]);
			blind.AddModule(new GamerFarm.Modules.CardBuyer(blind, blindMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock));
			at = Mark();
			(crafted, listed, more) = await SellInstead(blind, inventory);
			lines = Said(blind, at);
			Check("can't decide: the wallet not answering - a price known from before keeps the valuable set back; the other is crafted, both said",
				crafted.SequenceEqual([590830u]) && (listed.Count == 0) && more
				&& lines.Contains("INFO - Arcane Raise -: not crafted yet · couldn't price its cards · a card is worth 1.97 CAD")
				&& lines.Contains("INFO s&box: crafted · couldn't price its cards"),
				string.Join(" / ", lines));

			// Buying cards on but its module not running, and a game with two sets ready: said, never silent.
			var lone = NewAccount();
			var lonePicks = await GamerFarm.Modules.SetSale.ChooseAsync(lone, [new(590830, 0, 1), new(603750, 0, 2), new(440, 1, 1)], inventory, CancellationToken.None);
			Check("skipped: buying cards not running (and the wallet's money not known) - waits with its reason; 1.8.2: two sets of a game ready, and a foil set, are weighed too - the same",
				(lonePicks.Count == 3) && lonePicks[0] is { Choice: GamerFarm.Modules.SetSale.Choice.Wait, Quiet: false, Worth: "" } && (lonePicks[0].Reason.ToEnglish() == "buying cards isn't running")
				&& lonePicks[1] is { Choice: GamerFarm.Modules.SetSale.Choice.Wait, Quiet: false, Border: 0 } && (lonePicks[1].Reason.ToEnglish() == "buying cards isn't running")
				&& lonePicks[2] is { Choice: GamerFarm.Modules.SetSale.Choice.Wait, Quiet: false, Border: 1 } && (lonePicks[2].Reason.ToEnglish() == "buying cards isn't running"),
				string.Join(" | ", lonePicks.Select(static p => $"{p.Choice} {p.Reason.ToEnglish()}")));

			// More sets than one look weighs: the rest aren't crafted unweighed when they're known to be worth something.
			var many = NewAccount();
			var manyMarket = Market();
			many.AddModule(new GamerFarm.Modules.CardBuyer(many, manyMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock));
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(many, SteamKit2.ECurrencyCode.CAD);
			var manyPicks = await GamerFarm.Modules.SetSale.ChooseAsync(many, [new(590830, 0, 1), new(700, 0, 1), new(701, 0, 1), new(603750, 0, 1)], inventory, CancellationToken.None);
			Check("skipped: past the 3 sets a look weighs, a set known to be worth something waits for the next look",
				manyPicks[3] is { Choice: GamerFarm.Modules.SetSale.Choice.Wait, App: 603750 } && (manyPicks[3].Reason.ToEnglish() == "only 3 sets are weighed a look"),
				string.Join(" | ", manyPicks.Select(static p => $"{p.App} {p.Choice} {p.Reason.ToEnglish()}")));

			// Off: buying cards off - every set crafted, and nothing to say about it.
			var offBot = new GamerFarm.Core.Bot("craftoff" + Guid.NewGuid().ToString("N")[..6], new GamerFarm.Config.BotConfig { CraftBadges = true });
			bots.Add(offBot);
			var offPicks = await GamerFarm.Modules.SetSale.ChooseAsync(offBot, [new(603750, 0, 1)], inventory, CancellationToken.None);
			Check("off: with buying cards off every set is crafted as before, quietly - selling needs the money to be spent",
				offPicks.Single() is { Choice: GamerFarm.Modules.SetSale.Choice.Craft, Quiet: true } && (offPicks[0].Reason.ToEnglish() == "buying cards is off"));

			Check("craft preview: a command with its help - 'craft preview <account>' next to 'craft now <account>'",
				Commands.All.Single(static c => c.Name == "craft").Args.Contains("preview <account>", StringComparison.Ordinal)
				&& Src("docs/COMMANDS.md").Contains("craft now <account> \\| preview <account>", StringComparison.Ordinal));
		} finally {
			foreach (var b in bots) {
				await b.DisposeAsync();
			}

			GamerFarm.Core.MarketQuotes.Reset();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);

			TestTemp.Gone(root);   // tried again while a late write lets go (slow Macs)
		}
	}
}

/// <summary>The set finder against a pretend market search: its walk, its sets, buying's ranking and 'sets'.</summary>
static class SetFinderChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-setfinder-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Core.WalletRate.Reset();
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		string State(string name) => Path.Combine(root, "config", "state", name + "-" + Guid.NewGuid().ToString("N") + ".json");

		try {
			DateTime t0 = new(2026, 10, 19, 6, 0, 0, DateTimeKind.Utc);

			// ── the walk: page by page, cheapest first, a few pages a batch, on from where it stopped ──
			var big = new FakeSetMarket();
			for (int i = 0; i < 250; i++) {
				big.Add((uint) (1000 + (i / 5)), $"G{i / 5}", $"C{i % 5}", 3 + (i / 50), 10);
			}
			var walker = new GamerFarm.Core.SetFinder(State("walk"), big.Get);
			var first = await walker.BatchAsync(t0, CancellationToken.None);
			List<int> starts = [.. big.Asked.Where(static a => !a.Contains("category_Game=app_", StringComparison.Ordinal)).Select(FakeSetMarket.Start)];
			Check("set finder: with no list yet, a batch walks a page or two of the cheapest cards, paging by what came back, cheapest first",
				(first.Pages == GamerFarm.Core.SetFinder.PagesABatch) && (first.Sets == 0) && starts.SequenceEqual(Enumerable.Range(0, GamerFarm.Core.SetFinder.PagesABatch).Select(static i => i * 10))
				&& big.Asked.All(static a => a.Contains(GamerFarm.Core.MarketSearch.CheapestFirst, StringComparison.Ordinal) || a.Contains("category_Game=app_", StringComparison.Ordinal))
				&& big.Asked.All(static a => !a.Contains("currency=", StringComparison.Ordinal) && a.Contains("cardborder_0", StringComparison.Ordinal)),
				string.Join(",", starts));
			big.Asked.Clear();
			var second = await walker.BatchAsync(t0.AddMinutes(20), CancellationToken.None);
			int next = big.Asked.Where(static a => !a.Contains("category_Game=app_", StringComparison.Ordinal)).Select(FakeSetMarket.Start).First();
			Check("set finder: the next batch reads the games it saw whole first, with the game's own search - then walks on where it stopped",
				(second.Sets == 4) && big.Asked.Take(4).All(static a => a.Contains("category_Game=app_", StringComparison.Ordinal)) && (next == GamerFarm.Core.SetFinder.PagesABatch * 10),
				$"{second}; next page at {next}");

			// The market says slow down: the batch stops at once, and the next goes on from the same place.
			big.Asked.Clear();
			big.FailFrom = 1;
			var slowed = await walker.BatchAsync(t0.AddMinutes(40), CancellationToken.None);
			int afterSlow = walker.Covered(t0.AddMinutes(40)).Walked;
			int askedWhileSlow = big.Asked.Count;
			big.FailFrom = null;
			big.Asked.Clear();
			await walker.BatchAsync(t0.AddMinutes(60), CancellationToken.None);
			int resumed = big.Asked.Where(static a => !a.Contains("category_Game=app_", StringComparison.Ordinal)).Select(FakeSetMarket.Start).First();
			Check("set finder: the market not answering ends the batch at once - nothing more asked - and the next batch goes on from there",
				slowed.Stopped && (slowed.Pages == 0) && (slowed.Sets == 1) && (askedWhileSlow == 2) && (resumed == afterSlow), $"{slowed} asked {askedWhileSlow} walked {afterSlow} resumed {resumed}");

			// The day's cards, then nothing more of the walk until tomorrow - when it starts from the top again.
			var huge = new FakeSetMarket();
			for (int i = 0; i < GamerFarm.Core.SetFinder.DailyCards + 200; i++) {
				huge.Add((uint) (5000 + (i / 5)), $"H{i / 5}", $"C{i % 5}", 3 + (i / 1000), 10);
			}
			var daily = new GamerFarm.Core.SetFinder(State("daily"), huge.Get);
			int batches = 0;
			while ((daily.Covered(t0).Walked < GamerFarm.Core.SetFinder.DailyCards) && (batches < 100)) {
				await daily.BatchAsync(t0, CancellationToken.None);
				batches++;
			}
			huge.Asked.Clear();
			var capped = await daily.BatchAsync(t0.AddHours(1), CancellationToken.None);
			int walkedToday = daily.Covered(t0.AddHours(1)).Walked;
			huge.Asked.Clear();
			await daily.BatchAsync(t0.AddDays(1), CancellationToken.None);
			int firstWalk = huge.Asked.Where(static a => !a.Contains("category_Game=app_", StringComparison.Ordinal)).Select(FakeSetMarket.Start).First();
			Check("set finder: the walk - a slow extra now - reads at most the day's cards a day, then only sets until tomorrow - and a new day walks from the top again",
				(capped.Pages == 0) && (walkedToday == GamerFarm.Core.SetFinder.DailyCards) && (GamerFarm.Core.SetFinder.DailyCards == 600) && (batches < 100) && (firstWalk == 0),
				$"{capped} after {batches} batches, walked {walkedToday}, then {firstWalk}");
			string finderSrc = Src("src/GamerFarm/Core/SetFinder.cs");
			Check("set finder: every request goes through the price book's queue (its gap, the hourly cap, its pause), as the background",
				finderSrc.Contains("PriceBook.Background.Value = true;\n\t\t(string? json, _) = await PriceBook.MarketGetAsync(pathAndQuery, ct)", StringComparison.Ordinal)
				&& finderSrc.Contains("(PriceBook.PausedUntil == null) && (PriceBook.SearchesBackAt == null)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Program.cs").Contains("GamerFarm.Core.SetFinder.Start(manager);", StringComparison.Ordinal));
			Check("set finder: a batch every 15 to 30 minutes, and only while an account buys full sets or 'sets' was asked in the last day",
				Enumerable.Range(0, 50).Select(static _ => GamerFarm.Core.SetFinder.BatchGap()).All(static g => (g >= TimeSpan.FromMinutes(15)) && (g <= TimeSpan.FromMinutes(30)))
				&& !daily.Looking([], t0) && AskedLooks(daily, t0) && !daily.Looking([], t0.AddDays(2)));

			// ── a set is known only when every card of it was seen ──
			var small = new FakeSetMarket();
			small.AddSet(100, "Cheap", 5, 4, 10);                    // 0.20, every card listed 10 times
			small.AddSet(200, "Thin", 4, 4, 10);
			small.Add(200, "Thin", "Card 5", 30, 1);                  // one dearer card, listed once
			small.AddSet(300, "Stray", 6, 9, 10);
			small.GameExtras[300] = 1;                               // its own search says there's one more than it hands back
			small.AddSet(400, "Unsold", 4, 5, 10);
			small.Add(400, "Unsold", "Card 5", 0, 0);                // nobody selling it
			var sf = new GamerFarm.Core.SetFinder(State("sets"), small.Get);
			var seenOnly = new GamerFarm.Core.SetFinder(State("seen"), small.Get);
			small.WalkOnly = true;
			await seenOnly.BatchAsync(t0, CancellationToken.None);
			small.WalkOnly = false;
			Check("set finder: cards seen in the walk alone aren't a set - its size has to be known",
				seenOnly.Known(t0).Count == 0);
			for (int i = 0; i < 6; i++) {
				await sf.BatchAsync(t0.AddMinutes(i), CancellationToken.None);
			}
			var known = sf.Known(t0.AddMinutes(10));
			Check("set finder: a set is known when every card of it was seen - the sum of each card's cheapest listing, the fewest listings of any card",
				known.Any(static k => (k.App == 100) && (k.UsdCents == 20) && (k.Cards.Count == 5) && (k.Depth == 10) && (k.Game == "Cheap"))
				&& known.Any(static k => (k.App == 200) && (k.UsdCents == 46) && (k.Depth == 1)),
				string.Join(" | ", known.Select(static k => $"{k.App}:{k.UsdCents}/{k.Cards.Count}/{k.Depth}")));
			Check("set finder: never a set its search didn't hand back whole, nor one with a card nobody sells",
				known.All(static k => k.App is not (300 or 400)), string.Join(",", known.Select(static k => k.App)));
			Check("set finder: the cheapest first", known.Select(static k => k.UsdCents).SequenceEqual(known.Select(static k => k.UsdCents).Order()));
			Check("set finder: a card not seen for two days and the set isn't known any more",
				sf.Known(t0.AddHours(49)).Count == 0);
			Check("set finder: an add-on's look at one set (2.0.3) - its name and cards while the prices are old (a card nobody sells counts too: the set's size is still right), never a set it couldn't read whole",
				(sf.SetOf(100, t0.AddHours(49)) is { Game: "Cheap" } one) && (one.Cards.Count == 5)
				&& one.Cards.SequenceEqual(known.Single(static k => k.App == 100).Cards)
				&& (sf.SetOf(400, t0.AddMinutes(10)) is { Game: "Unsold" } unsold) && (unsold.Cards.Count == 5)
				&& (sf.SetOf(300, t0.AddMinutes(10)) is null) && (sf.SetOf(100, t0.AddDays(31)) is null),
				$"{sf.SetOf(100, t0.AddHours(49))?.Cards.Count} 400:{sf.SetOf(400, t0.AddMinutes(10))?.Cards.Count} 300:{sf.SetOf(300, t0.AddMinutes(10)) is null} 31d:{sf.SetOf(100, t0.AddDays(31)) is null}");
			string kept = Path.Combine(root, "config", "state", "kept.json");
			var reread = new GamerFarm.Core.SetFinder(kept, small.Get);
			for (int i = 0; i < 6; i++) {
				await reread.BatchAsync(t0.AddMinutes(i), CancellationToken.None);
			}
			GamerFarm.Core.CacheJournal.WriteAll();   // 2.1.1: the way out writes what waited for the round of saves
			var again = new GamerFarm.Core.SetFinder(kept, small.Get);
			Check("set finder: what it knows is kept across a restart",
				(again.Known(t0.AddMinutes(10)).Count > 0) && again.Known(t0.AddMinutes(10)).Select(static k => k.App).SequenceEqual(reread.Known(t0.AddMinutes(10)).Select(static k => k.App)));

			// ── what was known before only says which game to read first, never a price ──
			DateTime t1 = t0.AddHours(50);
			small.Cards.Clear();
			small.AddSet(700, "Pricier", 5, 9, 10);                  // the walk sees these: 0.45
			small.AddSet(100, "Cheap", 5, 4, 10, walk: false);       // 100's cards aren't among the cheapest the walk reads any more
			var order = sf.ToFill(t1);
			Check("set finder: a set known cheap before is read again first - its old price only orders it, it isn't known",
				(order.Count >= 1) && (order[0] == 100) && sf.Known(t1).All(static k => k.App != 100),
				string.Join(",", order));

			// ── its sets as plain records, and outside ones taken in as candidates to read - never trusted ──
			var recs = sf.Records(t0.AddMinutes(10));
			Check("set finder: what it knows as plain, versioned records - the game, each card's market name, cheapest US cents, listings and when seen",
				recs.Any(static r => (r.Version == GamerFarm.Core.SetFinder.RecordVersion) && (r.App == 100) && (r.UsdCents == 20) && (r.Cards.Count == 5)
					&& r.Cards.All(static c => c.Hash.StartsWith("100-", StringComparison.Ordinal) && (c.Listings == 10) && (c.SeenUtc.Kind == DateTimeKind.Utc))),
				string.Join(" | ", recs.Select(static r => $"{r.App}:{r.UsdCents}")));
			var outside = new FakeSetMarket();
			outside.AddSet(777, "Outside", 5, 6, 10);                // really 0.30
			var merged = new GamerFarm.Core.SetFinder(State("merged"), outside.Get);
			GamerFarm.Core.SetFinder.RecordCard Rc(string h, int c, DateTime at) => new(h, c, 10, at);
			DateTime tm = t0;
			int took = merged.Merge([
				new(1, 777, [.. Enumerable.Range(1, 5).Select(i => Rc($"777-Card {i}", 1, tm.AddHours(-21)))]),    // says 0.05, a day ago
				new(2, 778, [.. Enumerable.Range(1, 5).Select(i => Rc($"778-Card {i}", 1, tm))]),                  // another version
				new(1, 779, [.. Enumerable.Range(1, 5).Select(i => Rc($"123-Card {i}", 1, tm))]),                  // another game's cards
				new(1, 780, [.. Enumerable.Range(1, 5).Select(i => Rc($"780-Card {i}", 1, tm.AddDays(1)))]),       // seen in the future
				new(1, 781, [.. Enumerable.Range(1, 5).Select(i => Rc($"781-Card {i}", 1, tm.AddDays(-3)))]),      // too old
			], tm);
			Check("set finder: an outside set read over 20 hours ago is only a candidate - never known, never a price - and a wrong or stale one isn't taken at all",
				(took == 1) && (merged.Known(tm).Count == 0) && merged.ToFill(tm).SequenceEqual([777u]), $"{took} {string.Join(",", merged.ToFill(tm))}");
			await merged.BatchAsync(tm, CancellationToken.None);
			Check("set finder: read on the real market, the outside set is known at the market's price, not the one it was said to cost",
				merged.Known(tm).SingleOrDefault() is { App: 777, UsdCents: 30 } && (outside.Asked.Count(static a => a.Contains("category_Game=app_777", StringComparison.Ordinal)) == 1),
				string.Join(",", merged.Known(tm).Select(static k => $"{k.App}:{k.UsdCents}")));

			// 1.8.3: one another copy read within the last 20 hours is known as it is - not read again by every copy.
			var fresh2 = new GamerFarm.Core.SetFinder(State("merged-fresh"), outside.Get);
			int askedBefore = outside.Asked.Count;
			int took2 = fresh2.Merge([new(1, 777, [.. Enumerable.Range(1, 5).Select(i => Rc($"777-Card {i}", 6, tm.AddHours(-1)))])], tm);
			await fresh2.BatchAsync(tm, CancellationToken.None);
			Check("set finder: an outside set read within 20 hours is known at its price, not read again, and never sent back as this copy's own",
				(took2 == 1) && fresh2.Known(tm).SingleOrDefault() is { App: 777, UsdCents: 30 } && !fresh2.ToFill(tm).Contains(777u)
				&& !outside.Asked.Skip(askedBefore).Any(static a => a.Contains("category_Game=app_777", StringComparison.Ordinal))
				&& (fresh2.Records(tm, own: true).Count == 0) && (fresh2.Records(tm).Count == 1),
				string.Join(",", fresh2.Known(tm).Select(static k => $"{k.App}:{k.UsdCents}")));

			// ── buying: the cheapest next level, a whole new set or a started badge ──
			var mkt = new FakeSetMarket();
			mkt.AddSet(900, "Never Played", 5, 4, 10);
			mkt.Cards.RemoveAll(static c => c.Hash == "900-Card 1");
			mkt.Add(900, "Never Played", "Card 1", 7, 10);            // 0.23 in all
			mkt.AddSet(901, "Maxed", 5, 3, 10);
			mkt.AddSet(902, "Started", 5, 3, 10);
			mkt.AddSet(903, "One Listing", 5, 3, 1);
			mkt.AddSet(904, "Just Sold", 5, 3, 10);
			mkt.AddSet(905, "Packs", 5, 3, 10);
			mkt.AddSet(906, "Next", 5, 6, 10);
			var finder = new GamerFarm.Core.SetFinder(State("buy"), mkt.Get);
			for (int i = 0; i < 8; i++) {
				await finder.BatchAsync(DateTime.UtcNow, CancellationToken.None);
			}
			var m = new FakeCardMarket();
			m.Sets[100] = new GamerFarm.Modules.CardSet(100, "Nearly", [.. Enumerable.Range(1, 5).Select(static i => $"100-Card {i}")], Enumerable.Range(1, 5).ToDictionary(static i => $"100-Card {i}", static _ => 100));
			m.Held[100] = Enumerable.Range(1, 4).ToDictionary(static i => $"100-Card {i}", static _ => 1);
			m.Books["100-Card 5"] = FakeCardMarket.B(150);
			m.Sets[902] = new GamerFarm.Modules.CardSet(902, "Started", [.. Enumerable.Range(1, 5).Select(static i => $"902-Card {i}")], Enumerable.Range(1, 5).ToDictionary(static i => $"902-Card {i}", static _ => 3));
			m.Held[902] = new() { ["902-Card 1"] = 1 };
			m.Levels[901] = 5;
			foreach (uint app in new uint[] { 900, 901, 902, 903, 904, 905, 906 }) {
				for (int i = 1; i <= 5; i++) {
					m.Books[$"{app}-Card {i}"] = FakeCardMarket.B(app == 900 ? (i == 1 ? 7 : 4) : 6, app == 903 ? 1 : 10);
				}
			}
			m.Cheapest.Add(950);   // the old way's game: never asked once the finder knows sets
			m.Sets[950] = new GamerFarm.Modules.CardSet(950, "Old Way", ["950-A"], new Dictionary<string, int> { ["950-A"] = 1 });
			m.Books["950-A"] = FakeCardMarket.B(1);
			var ledger = new GamerFarm.Modules.BuyLedger(State("buy-ledger"));
			ledger.AddSold(new GamerFarm.Modules.BuyLedger.SoldSet(DateTime.UtcNow, 904));
			var cfg = new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 1.75f };
			var plan = await GamerFarm.Modules.BuyPlan.MakeAsync(cfg, m, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None,
				boosting: [905], finder: finder);
			string ranked = string.Join(" | ", plan.Ranked.Select(static s => $"{s.App}{(s.FullSet ? "F" : "")}={s.Cost}"));
			Check("buying: a 0.23 set for a game never played goes before finishing a 1.50 badge - the cheapest next level first",
				(plan.Ranked.Count >= 2) && (plan.Ranked[0].App == 900) && plan.Ranked[0].FullSet && (plan.Ranked[0].Cost == 23)
				&& plan.Ranked.Any(static s => (s.App == 100) && !s.FullSet && (s.Cost == 150)) && (plan.Steps.FirstOrDefault()?.App == 900),
				ranked + " ; " + string.Join("; ", plan.Notes));
			Check("buying: the set finder's sets, not the old cheapest-cards list, once it knows any",
				plan.Ranked.All(static s => s.App != 950), ranked);
			Check("buying: never a maxed badge, a whole set of a game it holds cards of, a card listed once, a set just sold, nor a game the packs are working on",
				plan.Ranked.All(static s => (s.App is not (901 or 903 or 904 or 905)) && !((s.App == 902) && s.FullSet))
				&& plan.Notes.Any(static n => n.Contains("Just Sold", StringComparison.Ordinal)) && plan.Notes.Any(static n => n.Contains("Packs", StringComparison.Ordinal)),
				ranked + " ; " + string.Join("; ", plan.Notes));
			Check("buying: every card still priced on the real market, in the wallet's currency - not at the finder's dollars",
				plan.Ranked.First(static s => s.App == 900).Cards.Select(static c => c.Price).SequenceEqual([7L, 4, 4, 4, 4]) && (plan.Currency == 20));
			m.Books["900-Card 1"] = new GamerFarm.Modules.CardMarket.Book(1, 20, 11, [(1, 1), (6, 10)]);
			var dumpPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(cfg, m, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, boosting: [905], finder: finder);
			Check("buying: the dump rule still leaves out a set that only looks cheap",
				dumpPlan.Ranked.All(static s => s.App != 900) && dumpPlan.Notes.Any(static n => n.Contains("Never Played", StringComparison.Ordinal) && n.Contains("cheap listing", StringComparison.Ordinal)),
				string.Join("; ", dumpPlan.Notes));
			m.Books["900-Card 1"] = FakeCardMarket.B(7);

			// The finder's dollars in the wallet's money at the learned rate: a set dearer than the day's limit isn't priced at all.
			foreach ((string h, int usdCents, int cad) in new[] { ("a", 100, 140), ("b", 200, 280), ("c", 50, 70) }) {
				GamerFarm.Core.WalletRate.Observe(20, h, usdCents, cad, DateTime.UtcNow);
			}
			int readsBefore = m.Reads;
			var tight = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyFullSets = true, BuyDailyLimit = 0.25f },
				m, GamerFarm.Modules.SwapCost.None, ledger, null, DateTime.UtcNow, CancellationToken.None, boosting: [905], finder: finder);
			Check("buying: the finder's price in the wallet's money at the learned rate - a set over the day's limit isn't even priced, and it says so",
				tight.Ranked.All(static s => !s.FullSet) && (m.Reads - readsBefore is > 0 and <= 5)   // only the started badges' 1 + 4 missing cards (fewer: one dearer than the most per level)
				&& tight.Notes.Any(static n => n.Contains("Never Played", StringComparison.Ordinal) && n.Contains("0.32 CAD", StringComparison.Ordinal) && n.Contains("day's limit", StringComparison.Ordinal)),
				$"{m.Reads - readsBefore} reads; " + string.Join("; ", tight.Notes));

			// ── 'sets' ──
			var rows = finder.Cheapest(new Dictionary<uint, int> { [901] = 5, [906] = 2 }, 20, 20, DateTime.UtcNow);
			string said = GamerFarm.Commands.SetsSaid("new", rows, 20, new GamerFarm.Core.SetFinder.Coverage(2400, 180000, rows.Count, DateTime.UtcNow));
			Check("sets: the cheapest sets for badges it can still level (never one with a card listed once), in the wallet's money, with cards and XP per 1.00",
				rows.All(static r => r.App is not (901 or 903)) && rows.Any(static r => (r.App == 900) && (r.Wallet == 32)) && rows.Any(static r => (r.App == 906) && (r.Level == 2))
				&& said.Contains("new:  1. 0.21 CAD  Started - 5 cards, badge level 0, about 476 XP per 1.00", StringComparison.Ordinal)
				&& said.Contains(". 0.32 CAD  Never Played - 5 cards, badge level 0, about 312 XP per 1.00", StringComparison.Ordinal)
				&& said.Contains("prices in CAD at the rate learned from the market", StringComparison.Ordinal),
				said);
			Check("sets: how much of the market it has looked at, and when",
				said.Contains("set finder: looked at the 2,400 cheapest cards of 180,000 (1.3%) today", StringComparison.Ordinal) && said.Contains("last look", StringComparison.Ordinal), said);
			GamerFarm.Core.WalletRate.Reset();
			File.Delete(Path.Combine(root, "config", "state", "wallet-rates.json"));
			var usd = finder.Cheapest(null, 20, 20, DateTime.UtcNow);
			string saidUsd = GamerFarm.Commands.SetsSaid("new", usd, 20, new GamerFarm.Core.SetFinder.Coverage(0, 0, 0, null));
			Check("sets: no rate learned yet - US dollars, and said so; nothing known yet is said plainly",
				saidUsd.Contains("0.23 USD", StringComparison.Ordinal) && saidUsd.Contains("the CAD rate isn't learned yet", StringComparison.Ordinal)
				&& GamerFarm.Commands.SetsSaid("new", [], 20, new GamerFarm.Core.SetFinder.Coverage(0, 0, 0, null)).Contains("no whole sets known yet", StringComparison.Ordinal),
				saidUsd);
			string setsSrc = Src("src/GamerFarm/Commands.Sets.cs");
			Check("sets: a command in the help, read-only, and Steam chat fills in its own account",
				(GamerFarm.Commands.Resolve("sets")?.Name == "sets") && GamerFarm.Commands.DefaultsToThisBot("sets")
				&& !setsSrc.Contains("BuyAsync", StringComparison.Ordinal) && !setsSrc.Contains("Switches.Set", StringComparison.Ordinal) && !setsSrc.Contains("LookAsync", StringComparison.Ordinal));
			var nums = GamerFarm.Core.SwitchPreview.Buy(plan, cfg, true, "");
			Check("dashboard: the buying preview carries the cheapest sets and how far the finder has got",
				(nums.Market is { Count: > 0 } ms) && ms.Any(static r => (r.Game == "Never Played") && (r.Cost == "0.23 USD")) && (nums.Finder != null)
				&& Src("src/GamerFarm/wwwroot/app.js").Contains("function buyMarketHtml(d)", StringComparison.Ordinal));
			await SeedsAsync(check, root);

			await PacingAsync(check, root);
		} finally {
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Core.WalletRate.Reset();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}

	/// <summary>
	/// The set finder through the real price book (its own signed-out client answered here - nothing reaches Steam): a
	/// refusal stops it at once and the market's pause holds it; it only ever has the background's share of the hour, so
	/// the listings' reserve and everything else stay free.
	/// </summary>
	public static async Task PacingAsync(Action<string, bool, string> check, string root) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		const System.Reflection.BindingFlags All = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
		Type pb = typeof(GamerFarm.PriceBook);
		System.Reflection.FieldInfo F(string n) => pb.GetField(n, All)!;
		System.Reflection.PropertyInfo gapP = pb.GetProperty("GapForTests", All)!, capP = pb.GetProperty("HourCapForTests", All)!;
		object httpBefore = F("Http").GetValue(null)!, httpBBefore = F("HttpB").GetValue(null)!;
		string host = GamerFarm.Core.WebSession.Community.Host;

		void Fresh() {
			((System.Collections.IDictionary) typeof(GamerFarm.Core.Limiters).GetField("WebBackoff", All)!.GetValue(null)!).Remove(host);
			GamerFarm.Core.Limiters.Remember(host, DateTime.MinValue, 0);
			F("_coolLoaded").SetValue(null, true);
			F("_coolUntil").SetValue(null, DateTime.MinValue);
			F("_coolSeconds").SetValue(null, 0);
			F("_saidRefused").SetValue(null, false);
			F("_way").SetValue(null, 0);
			F("_goodWay").SetValue(null, 0);
			F("_refusedInRow").SetValue(null, 0);
			F("_checkFirst").SetValue(null, false);
			F("_searchOffUntil").SetValue(null, DateTime.MinValue);
			F("_searchOffMinutes").SetValue(null, 0);
			F("_searchDoubt").SetValue(null, -1);
			F("_lastCall").SetValue(null, DateTime.MinValue);
			Array.Fill((DateTime[]) F("AnsweredAt").GetValue(null)!, DateTime.UtcNow);
			pb.GetMethod("ForgetSent", All)!.Invoke(null, null);
			((System.Collections.Generic.Queue<DateTime>) F("BackgroundTimes").GetValue(null)!).Clear();
		}

		// A page of the cheapest cards, none for sale (so nothing goes in the price book), from a market of thousands.
		bool refuse = false;
		FakePing market = new((_, _) => Task.FromResult(refuse
			? new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests)
			: new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
				Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new {
					success = true, start = 0, pagesize = 10, total_count = 100000,
					results = Enumerable.Range(0, 10).Select(static i => new { hash_name = $"1{i}-Card", sell_listings = 0, sell_price = 0 })
				}))
			}));

		try {
			F("Http").SetValue(null, new HttpClient(market));
			F("HttpB").SetValue(null, new HttpClient(market));
			gapP.SetValue(null, 0d);
			DateTime now = DateTime.UtcNow;

			// ── refused: one request, then nothing until the market's pause is over ──
			Fresh();
			var finder = new GamerFarm.Core.SetFinder(Path.Combine(root, "config", "state", "pacing.json"));
			await finder.BatchAsync(now, CancellationToken.None);
			int walked = finder.Covered(now).Walked;
			int before = market.Calls;
			refuse = true;
			var refusedFirst = await finder.BatchAsync(now, CancellationToken.None);
			int afterFirst = market.Calls;
			var held = await finder.BatchAsync(now, CancellationToken.None);
			Check("set finder: a refused page ends the batch after that one request - no second try, and nothing more while the market is in doubt",
				refusedFirst.Stopped && (refusedFirst.Pages == 0) && (afterFirst - before == 1) && held.Stopped && (market.Calls == afterFirst),
				$"{refusedFirst} then {held}; {afterFirst - before} sent, then {market.Calls - afterFirst}");

			// Refused again once the ladder has started: the pause steps up, and every batch sends nothing until it's over.
			Fresh();
			F("_coolSeconds").SetValue(null, 90);
			before = market.Calls;
			var stepped = await finder.BatchAsync(now, CancellationToken.None);
			int afterStep = market.Calls;
			var paused = await finder.BatchAsync(now, CancellationToken.None);
			Check("set finder: refused while the market's pause ladder is on - it pauses longer (the price book's ladder), and nothing is sent until the pause is over",
				stepped.Stopped && (afterStep - before == 1) && (GamerFarm.PriceBook.PausedUntil is { } until) && (until > DateTime.UtcNow.AddMinutes(4))
				&& paused.Stopped && (market.Calls == afterStep) && (finder.Covered(now).Walked == walked),
				$"{afterStep - before} sent, paused until {GamerFarm.PriceBook.PausedUntil}, then {market.Calls - afterStep}");

			// Over, and the market answers: it goes on from where it was, by itself.
			Fresh();
			refuse = false;
			var resumed = await finder.BatchAsync(now, CancellationToken.None);
			Check("set finder: once the pause is over it carries on from where it stopped",
				!resumed.Stopped && (resumed.Pages > 0) && (finder.Covered(now).Walked == walked + (resumed.Pages * 10)), $"{resumed} walked {finder.Covered(now).Walked}");

			// ── the background's share of the hour only: listings, purchases and everything else keep their room ──
			Fresh();
			capP.SetValue(null, 40);
			before = market.Calls;
			var greedy = new GamerFarm.Core.SetFinder(Path.Combine(root, "config", "state", "pacing-share.json"));
			for (int i = 0; i < 30; i++) {
				await greedy.BatchAsync(now, CancellationToken.None);
			}
			int finderSent = market.Calls - before;

			static async Task<bool> AsListing() {
				GamerFarm.PriceBook.ForListing.Value = true;
				return (await GamerFarm.PriceBook.MarketGetAsync("/market/priceoverview/?appid=753&currency=1&market_hash_name=10-Card", CancellationToken.None)).Asked;
			}

			bool listing = await AsListing();
			bool other = (await GamerFarm.PriceBook.MarketGetAsync("/market/priceoverview/?appid=753&currency=1&market_hash_name=11-Card", CancellationToken.None)).Asked;
			Check("set finder: only the background's share of the hour (half the cap) - the listings' reserve and the rest stay free",
				(finderSent == GamerFarm.PriceBook.BackgroundShare) && (GamerFarm.PriceBook.BackgroundShare == 20) && listing && other,
				$"the finder sent {finderSent} of a cap of 40; a listing {(listing ? "went" : "waited")}, another request {(other ? "went" : "waited")}");
		} finally {
			capP.SetValue(null, null);
			gapP.SetValue(null, null);
			F("Http").SetValue(null, httpBefore);
			F("HttpB").SetValue(null, httpBBefore);
			Fresh();
			Array.Fill((DateTime[]) F("AnsweredAt").GetValue(null)!, DateTime.MinValue);
			GamerFarm.Core.Limiters.Remember("market", DateTime.MinValue, 0);
		}
	}

	/// <summary>The public cheapest-sets lists: read politely, once a day, only as which games to read first.</summary>
	public static async Task SeedsAsync(Action<string, bool, string> check, string root) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		DateTime now = new(2026, 10, 19, 8, 0, 0, DateTimeKind.Utc);
		string NewState() => Path.Combine(root, "config", "state", "seeds-" + Guid.NewGuid().ToString("N") + ".json");

		// A saved sample of each list, as the sites sent them (October 2026), cut down.
		const string Sce = """{"data":[[["603750","- Arcane Raise -"],5,"$3.49",1792385898,1],[["730","Counter-Strike 2"],5,"$0.21",1792381037,1],[["1714080","---Red---Tether--&gt;"],9,"$5.53",1792372087,1],[["4242","Nobody Sells"],6,"$0.01",1792372087,0],[["1181000","UBERMOSH:OMEGA"],5,"$0.26",1792376497,1],[["99","Big"],7,"$1,234.50",1792376497,1]]}""";
		const string Tools = """{"game_count":3,"sets":[{"added":1411060529,"normal":{"count":9,"std":"0.01","price":"0.48","avg":"0.05","quantity":788},"appid":"221540","game":"Defense Grid 2","true_count":9},{"normal":{"count":8,"price":"1.35"},"appid":"1575980","game":"UsoNatsu"},{"normal":{"count":5,"price":"0.20"},"appid":"730","game":"Counter-Strike 2"}]}""";
		Check("seeds: steamcardexchange.net's list read - games on the market, the cheapest set first, at most so many",
			GamerFarm.Core.SetSeeds.ParseCardExchange(Sce, 1000)!.SequenceEqual(new uint[] { 730, 1181000, 603750, 1714080, 99 }) && GamerFarm.Core.SetSeeds.ParseCardExchange(Sce, 2)!.SequenceEqual(new uint[] { 730, 1181000 }),
			string.Join(",", GamerFarm.Core.SetSeeds.ParseCardExchange(Sce, 1000)!));
		Check("seeds: steam.tools' list read the same way, and a page that isn't a list is nothing",
			GamerFarm.Core.SetSeeds.ParseSteamTools(Tools, 1000)!.SequenceEqual(new uint[] { 730, 221540, 1575980 })
			&& (GamerFarm.Core.SetSeeds.ParseCardExchange("""{"error":"nope"}""", 10) == null) && (GamerFarm.Core.SetSeeds.ParseSteamTools("[]", 10) == null));

		// robots.txt, as each site has it, and the rules it's read by.
		const string SceRobots = "User-agent: SEOkicks-Robot\nDisallow: /\n\nUser-agent: SemrushBot\nDisallow: /";
		const string ToolsRobots = "User-agent: *\nDisallow: /cards/*\nAllow: /cards/$\nAllow: /cards/index.html\n\nDisallow: /itemvalue/*\nAllow: /itemvalue/$";
		Check("seeds: robots.txt followed - steamcardexchange.net's lets it read the list; steam.tools' keeps it off its /cards/ files",
			GamerFarm.Core.SetSeeds.Allowed(SceRobots, "gamer.farm", "/api/request.php?GetBadgePrices_Guest")
			&& !GamerFarm.Core.SetSeeds.Allowed(ToolsRobots, "gamer.farm", "/cards/set_data.json") && GamerFarm.Core.SetSeeds.Allowed(ToolsRobots, "gamer.farm", "/cards/"));
		Check("seeds: a group naming gamer.farm is the one it follows, the longest rule wins, and Allow on a tie",
			!GamerFarm.Core.SetSeeds.Allowed("User-agent: *\nAllow: /\n\nUser-agent: gamer.farm\nDisallow: /api/", "gamer.farm", "/api/request.php")
			&& GamerFarm.Core.SetSeeds.Allowed("User-agent: *\nDisallow: /api/\nAllow: /api/request.php", "gamer.farm", "/api/request.php?x")
			&& GamerFarm.Core.SetSeeds.Allowed("User-agent: *\nDisallow:", "gamer.farm", "/anything")
			&& !GamerFarm.Core.SetSeeds.Allowed("User-agent: *\nDisallow: /", "gamer.farm", "/api/request.php"));

		// Read through a pretend web: what's asked, and what each answer does.
		string big = System.Text.Json.JsonSerializer.Serialize(new { data = Enumerable.Range(1, 120).Select(static i => new object[] { new[] { (5000 + i).ToString(System.Globalization.CultureInfo.InvariantCulture), $"G{i}" }, 5, "$" + (i / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), 1792385898, 1 }) });
		GamerFarm.Core.SetSeeds.Source sce = GamerFarm.Core.SetSeeds.Sources.Single(static x => x.Name == "steamcardexchange.net");
		GamerFarm.Core.SetSeeds.Source tools = GamerFarm.Core.SetSeeds.Sources.Single(static x => x.Name == "steam.tools");
		List<string> asked = [];
		Dictionary<string, (int Status, string? Body)> web = [];
		Task<(int Status, string? Body)> Fetch(Uri u, CancellationToken ct) {
			asked.Add(u.ToString());
			return Task.FromResult(web.TryGetValue(u.ToString(), out var a) ? a : (0, (string?) null));
		}
		string Robots(GamerFarm.Core.SetSeeds.Source x) => new Uri(x.List, "/robots.txt").ToString();

		web[Robots(sce)] = (200, SceRobots);
		web[sce.List.ToString()] = (200, big);
		web[Robots(tools)] = (403, null);   // cdn.steam.tools, October 2026
		var finder = new GamerFarm.Core.SetFinder(NewState());
		int given = await GamerFarm.Core.SetSeeds.ReadAsync(finder, Fetch, now, CancellationToken.None);
		var order = finder.ToFill(now);
		Check("seeds: robots.txt first, then the list - and a site whose robots.txt won't answer is left alone (steam.tools today)",
			asked.SequenceEqual(new[] { Robots(sce), sce.List.ToString(), Robots(tools) }), string.Join(" | ", asked));
		Check("seeds: the games go to the finder as the ones to read first, in the list's order - never a known set, no price kept",
			(given == 120) && order.Take(3).SequenceEqual(new uint[] { 5001, 5002, 5003 }) && (finder.Known(now).Count == 0) && (finder.Records(now).Count == 0),
			$"{given}: {string.Join(",", order.Take(5))}");
		asked.Clear();
		await GamerFarm.Core.SetSeeds.ReadAsync(finder, Fetch, now.AddHours(20), CancellationToken.None);
		Check("seeds: at most once a day", asked.Count == 0, string.Join(" | ", asked));

		var refusing = new GamerFarm.Core.SetFinder(NewState());
		web[Robots(sce)] = (200, "User-agent: *\nDisallow: /api/");
		asked.Clear();
		int none = await GamerFarm.Core.SetSeeds.ReadAsync(refusing, Fetch, now, CancellationToken.None, [sce]);
		Check("seeds: robots.txt saying no - the list is never asked for", (none == 0) && asked.SequenceEqual(new[] { Robots(sce) }) && (refusing.ToFill(now).Count == 0), string.Join(" | ", asked));

		web.Clear();   // nothing answers, and steam.tools says slow down
		web[Robots(tools)] = (429, null);
		asked.Clear();
		var down = new GamerFarm.Core.SetFinder(NewState());
		int nothing = await GamerFarm.Core.SetSeeds.ReadAsync(down, Fetch, now, CancellationToken.None);
		var market = new FakeSetMarket();
		market.AddSet(100, "Cheap", 5, 4, 10);
		var stillWorks = new GamerFarm.Core.SetFinder(NewState(), market.Get);
		await GamerFarm.Core.SetSeeds.ReadAsync(stillWorks, Fetch, now, CancellationToken.None);
		await stillWorks.BatchAsync(now, CancellationToken.None);   // the walk sees it
		await stillWorks.BatchAsync(now.AddMinutes(20), CancellationToken.None);   // and its set is read whole
		Check("seeds: a site down, or saying slow down, is skipped at its robots.txt - and the finder works on by itself",
			(nothing == 0) && (asked.Count == 4) && asked.All(static a => a.EndsWith("/robots.txt", StringComparison.Ordinal)) && (stillWorks.Known(now).SingleOrDefault()?.App == 100),
			string.Join(" | ", asked));

		web[Robots(sce)] = (200, SceRobots);
		web[sce.List.ToString()] = (200, "<!DOCTYPE html><title>Maintenance</title>");
		var garbled = new GamerFarm.Core.SetFinder(NewState());
		int unread = await GamerFarm.Core.SetSeeds.ReadAsync(garbled, Fetch, now, CancellationToken.None, [sce]);
		web[sce.List.ToString()] = (200, Sce);   // a real list, but too short to trust it's whole
		var shortList = new GamerFarm.Core.SetFinder(NewState());
		int tooShort = await GamerFarm.Core.SetSeeds.ReadAsync(shortList, Fetch, now, CancellationToken.None, [sce]);
		Check("seeds: a page that can't be read reliably is skipped", (unread == 0) && (tooShort == 0) && (garbled.ToFill(now).Count == 0) && (shortList.ToFill(now).Count == 0));
		Check("seeds: an honest name - gamer.farm set finder",
			GamerFarm.Core.SetSeeds.Agent.StartsWith("gamer.farm set finder/", StringComparison.Ordinal) && (GamerFarm.Core.SetSeeds.RobotName == "gamer.farm"));
	}

	/// <summary>'sets' asked: it looks for the next day.</summary>
	private static bool AskedLooks(GamerFarm.Core.SetFinder f, DateTime at) {
		f.Asked(at);
		return f.Looking([], at.AddHours(23));
	}
}

/// <summary>A pretend market search for the set finder: normal trading cards, ten a page, cheapest first or one game's.</summary>
sealed class FakeSetMarket {
	public List<(string Hash, string Game, int Price, int Listings, bool Walk)> Cards { get; } = [];
	public List<string> Asked { get; } = [];

	/// <summary>Once this many requests have been asked, no answer - the market saying slow down.</summary>
	public int? FailFrom { get; set; }

	/// <summary>Only the walk answers; a game's own search doesn't.</summary>
	public bool WalkOnly { get; set; }

	/// <summary>How many more a game's own search says it has than it hands back.</summary>
	public Dictionary<uint, int> GameExtras { get; } = [];

	public void Add(uint app, string game, string card, int price, int listings, bool walk = true) => Cards.Add(($"{app}-{card}", game, price, listings, walk));

	public void AddSet(uint app, string game, int size, int price, int listings, bool walk = true) {
		for (int i = 1; i <= size; i++) {
			Add(app, game, $"Card {i}", price, listings, walk);
		}
	}

	public static int Start(string path) => int.Parse(System.Text.RegularExpressions.Regex.Match(path, @"start=(\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

	public Task<string?> Get(string path, CancellationToken ct) {
		Asked.Add(path);

		if ((FailFrom is int f) && (Asked.Count > f)) {
			return Task.FromResult<string?>(null);
		}

		int start = Start(path);
		var game = System.Text.RegularExpressions.Regex.Match(path, @"category_Game=app_(\d+)");
		List<(string Hash, string Game, int Price, int Listings, bool Walk)> all;
		int extras = 0;

		if (game.Success) {
			if (WalkOnly) {
				return Task.FromResult<string?>(null);
			}

			string prefix = game.Groups[1].Value + "-";
			all = [.. Cards.Where(c => c.Hash.StartsWith(prefix, StringComparison.Ordinal))];
			extras = GameExtras.GetValueOrDefault(uint.Parse(game.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
		} else {
			all = [.. Cards.Where(static c => c.Walk && (c.Listings > 0)).OrderBy(static c => c.Price).ThenBy(static c => c.Hash, StringComparer.Ordinal)];
		}

		List<Dictionary<string, object>> results = [.. all.Skip(start).Take(10).Select(static c => new Dictionary<string, object> {
			["hash_name"] = c.Hash, ["sell_listings"] = c.Listings, ["sell_price"] = c.Price,
			["asset_description"] = new Dictionary<string, string> { ["type"] = $"{c.Game} Trading Card" }
		})];

		return Task.FromResult<string?>(System.Text.Json.JsonSerializer.Serialize(new { success = true, start, pagesize = 10, total_count = all.Count + extras, results }));
	}
}

/// <summary>
/// The 1.8.2 fixes to buying cards (a purchase's status asked as Steam's market page asks it, the inventory as proof,
/// purchases finished as soon as the owner confirms them, Steam's "too many waiting"), the gems rule, and spare items
/// keeping to settings changed while a look runs. Fakes only - nothing reaches Steam.
/// </summary>
static class BuyFixChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-buyfix-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		List<GamerFarm.Core.Bot> bots = [];

		GamerFarm.Core.Bot NewBot(GamerFarm.Config.BotConfig? cfg = null) {
			var b = new GamerFarm.Core.Bot("bf-" + Guid.NewGuid().ToString("N")[..8], cfg ?? new GamerFarm.Config.BotConfig { CraftBadges = true });
			bots.Add(b);
			return b;
		}

		const string Placed = "{\"success\":1,\"buy_orderid\":\"5001\"}";
		const string Filled = "{\"success\":1,\"active\":0,\"purchased\":1,\"quantity\":\"1\",\"purchases\":[{\"price_total\":7}]}";
		var wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 2);

		async Task<(GamerFarm.Modules.BuyAnswer Answer, FakeMarketWeb Inner, PageMarketWeb Web)> Buy(Action<FakeMarketWeb> setup) {
			var inner = new FakeMarketWeb();
			setup(inner);
			var web = new PageMarketWeb(inner);
			var answer = await new GamerFarm.Core.SteamCardMarket(NewBot(), web).BuyAsync(new GamerFarm.Modules.BuyOrder(730, "730-Card", 9, 0, wallet), null, CancellationToken.None);
			return (answer, inner, web);
		}

		ProofMarket Market() {
			var m = new FakeCardMarket();
			m.Sets[100] = new GamerFarm.Modules.CardSet(100, "Hundred", ["100-Card 1", "100-Card 2"], new Dictionary<string, int> { ["100-Card 1"] = 5, ["100-Card 2"] = 5 });
			m.Held[100] = new() { ["100-Card 1"] = 1 };
			m.Books["100-Card 1"] = FakeCardMarket.B(9);
			m.Books["100-Card 2"] = FakeCardMarket.B(9);
			return new ProofMarket(m);
		}

		GamerFarm.Modules.CardBuyer Buyer(GamerFarm.Core.Bot b, GamerFarm.Modules.ICardMarket m) {
			GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
			return new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) { ProofWait = static () => TimeSpan.Zero, SendGap = static () => TimeSpan.Zero };
		}

		try {
			// ── a buy order's status, asked as Steam's market page asks it ──
			var filled = await Buy(w => { w.Orders.Enqueue((Placed, true)); w.Statuses.Enqueue(Filled); });
			Check("order status: asked from the card's market page, as Steam's own page asks it - and bought",
				(filled.Answer is { Result: GamerFarm.Modules.BuyResult.Bought, Paid: 7 }) && (filled.Web.Referers.Count > 0)
				&& filled.Web.Referers.All(static r => r.StartsWith("https://steamcommunity.com/market/listings/753/730-Card", StringComparison.Ordinal)),
				$"{filled.Answer} {string.Join(",", filled.Web.Referers)}");
			var bare = await Buy(w => { w.Orders.Enqueue((Placed, true)); w.Statuses.Enqueue(null); });
			int bareLooks = bare.Inner.Calls.Count(static c => c == "status:5001");
			Check("order status: no answer (Steam's 400 []) - not asked again and again: taken back, asked once more, unsure and counted",
				(bare.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 9, Order: "5001" }) && (bareLooks <= 2)
				&& (bare.Inner.Calls.Count(static c => c == "cancel:5001") == 1),
				$"{bare.Answer} {string.Join(",", bare.Inner.Calls)}");
			var earlierInner = new FakeMarketWeb();
			earlierInner.Statuses.Enqueue(Filled);
			var earlierWeb = new PageMarketWeb(earlierInner);
			var earlier = await new GamerFarm.Core.SteamCardMarket(NewBot(), earlierWeb).CheckOrderAsync("6001", 9, "753-Card", CancellationToken.None);
			Check("order status: an earlier order is asked about from its card's page (Steam answers 400 [] from anywhere else)",
				(earlier.Result == GamerFarm.Modules.BuyResult.Bought) && (earlierWeb.Referers.Count > 0)
				&& earlierWeb.Referers.All(static r => r == "https://steamcommunity.com/market/listings/753/753-Card"),
				string.Join(",", earlierWeb.Referers));
			string marketSrc = Src("src/GamerFarm/Core/SteamCardMarket.cs");
			Check("order status: the real web session sends the page with it",
				marketSrc.Contains("bot.Web.GetFromAsync(url, referer, ct)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/WebSession.cs").Contains("SendAsync(url, null, referer, true, ct)", StringComparison.Ordinal));

			// ── the inventory as proof ──
			var proofBot = NewBot();
			var proof = Market();
			proof.Inner.Answer = GamerFarm.Modules.BuyResult.Unsure;
			proof.Inner.OrderId = "8001";
			proof.Assets = new() { ["100-Card 2"] = ["11"] };
			proof.Inner.DuringBuy = () => proof.Assets = new() { ["100-Card 2"] = ["11", "12"] };
			var proofBuyer = Buyer(proofBot, proof);
			var proofResult = await proofBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var proven = proofBuyer.Ledger.All;
			Check("inventory proof: Steam didn't say, the card arrived after the order - bought, at what was counted, its copy noted",
				proven is [{ Pending: false, Asset: "12", Cents: 9, Order: "8001", Before: ["11"] }] && (proofBuyer.Ledger.OpenOrders.Count == 0)
				&& (proofBuyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-1)) == 9) && (proofResult.Problem.Length == 0) && (proof.FreshReads == 1),
				proofResult.Problem + " / " + string.Join(" | ", proven));

			var twiceBot = NewBot();
			var twice = Market();
			twice.Inner.Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 1);   // blocked: only the sweep runs
			twice.Assets = new() { ["100-Card 2"] = ["11", "12"] };
			var twiceBuyer = Buyer(twiceBot, twice);
			DateTime t0 = DateTime.UtcNow.AddHours(-1);
			twiceBuyer.Ledger.Add(new(t0, 9, 20, 100, "100-Card 2", Pending: true, Order: "a1", Key: "k1", Before: ["11"]));
			twiceBuyer.Ledger.Add(new(t0.AddMinutes(1), 9, 20, 100, "100-Card 2", Pending: true, Order: "b2", Key: "k2", Before: ["11"]));
			await twiceBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var twiceAll = twiceBuyer.Ledger.All;
			Check("inventory proof: one new copy proves one purchase, never two - the other stays counted and asked about",
				(twiceAll.Count(static e => e is { Pending: false, Asset: "12" }) == 1) && twiceAll.Any(static e => e is { Key: "k2", Pending: true, Asset: null })
				&& (twiceBuyer.Ledger.SpentSince(DateTime.UtcNow.AddDays(-1)) == 18),
				string.Join(" | ", twiceAll));

			var saidBot = NewBot();
			var said = Market();
			said.Inner.Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 1);
			said.Assets = new() { ["100-Card 2"] = ["11", "12"] };
			var saidBuyer = Buyer(saidBot, said);
			saidBuyer.ProofGap = TimeSpan.Zero;
			saidBuyer.Ledger.Add(new(t0, 9, 20, 100, "100-Card 2", Pending: true, Order: "c3", Key: "k3", Before: ["11"]));
			saidBuyer.Ledger.Add(new(t0.AddMinutes(1), 9, 20, 100, "100-Card 2", Order: "d4", Key: "k4"));   // Steam said this one was bought
			await saidBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			bool heldBack = saidBuyer.Ledger.All.Any(static e => e is { Key: "k3", Pending: true });
			said.Assets = new() { ["100-Card 2"] = ["11", "12", "13"] };
			await saidBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("inventory proof: a copy another purchase of the same card brought isn't taken as proof - a second new copy is",
				heldBack && saidBuyer.Ledger.All.Any(static e => e is { Key: "k3", Pending: false, Asset: "13" }), string.Join(" | ", saidBuyer.Ledger.All));

			var blindBot = NewBot();
			var blind = Market();
			blind.Inner.Answer = GamerFarm.Modules.BuyResult.Unsure;
			blind.Inner.OrderId = "8002";
			blind.Assets = null;
			var blindBuyer = Buyer(blindBot, blind);
			await blindBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("inventory proof: the inventory can't be read - it stays unsure, counted as spent, its order asked about again",
				blindBuyer.Ledger.All is [{ Pending: true, Order: "8002", Before: null }] && (blindBuyer.Ledger.OpenOrders.Count == 1), string.Join(" | ", blindBuyer.Ledger.All));
			string buyerSrc = Src("src/GamerFarm/Modules/CardBuyer.cs");
			Check("inventory proof: gently - one inventory read a minute at most, the first a little after the purchase, and never two reads within 20 seconds",
				buyerSrc.Contains("public TimeSpan ProofGap { get; set; } = TimeSpan.FromMinutes(1);", StringComparison.Ordinal)
				&& buyerSrc.Contains("public Func<TimeSpan> ProofWait { get; set; } = static () => Rng.Seconds(15, 30);", StringComparison.Ordinal)
				&& marketSrc.Contains("InventoryGap = TimeSpan.FromSeconds(20)", StringComparison.Ordinal));

			// ── bought as soon as the owner confirms it on the phone ──
			var phoneBot = NewBot();
			var phone = Market();
			phone.Inner.Answer = GamerFarm.Modules.BuyResult.Waiting;
			var phoneBuyer = Buyer(phoneBot, phone);
			await phoneBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			bool dueFirst = phoneBuyer.PhoneDue(DateTime.UtcNow);
			await phoneBuyer.PhoneRoundAsync(CancellationToken.None);
			bool dueAfter = phoneBuyer.PhoneDue(DateTime.UtcNow);
			Check("phone: between looks a waiting purchase is sent again with its own confirmation - the same order, never a new one (no new prompt)",
				dueFirst && !dueAfter && phone.Inner.Resumed.SequenceEqual([("100-Card 2", "c1")]) && (phone.Inner.Bought.Count == 1) && (phoneBuyer.Ledger.OnPhone.Count == 1),
				string.Join(",", phone.Inner.Resumed));
			phone.Inner.ResumeAnswers.Enqueue(new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Bought, 9, "", "o1"));
			var confirmed = await phoneBuyer.PhoneRoundAsync(CancellationToken.None);
			Check("phone: confirmed on the phone - bought at the next round, minutes later, not at the next look hours later",
				(confirmed.Confirmed == 1) && phoneBuyer.Ledger.All is [{ Pending: false, Order: "o1", Confirm: null }] && !phoneBuyer.PhoneDue(DateTime.UtcNow.AddHours(1))
				&& (phone.Inner.Bought.Count == 1),
				string.Join(" | ", phoneBuyer.Ledger.All));
			var offBot = NewBot();
			var off = Market();
			off.Inner.Answer = GamerFarm.Modules.BuyResult.Waiting;
			var offBuyer = Buyer(offBot, off);
			await offBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			GamerFarm.Core.Switches.Set(offBot, GamerFarm.Core.Switches.Buy, false);
			await offBuyer.PhoneRoundAsync(CancellationToken.None);
			Check("phone: with buying turned off nothing is sent again - it waits, still counted, and is let go after a day",
				(off.Inner.Resumed.Count == 0) && (offBuyer.Ledger.OnPhone.Count == 1));
			Check("phone: finishing what the owner confirmed runs outside a human-mode account's day; nothing new starts outside it",
				buyerSrc.Contains("await ResumePhoneAsync(ct, Stopped(finishing: true) == null, result)", StringComparison.Ordinal)
				&& buyerSrc.Contains("if (!finishing && !midSet && !Gate.Open) {", StringComparison.Ordinal)
				&& buyerSrc.Contains("if (Stopped(midSet: !ReferenceEquals(card, step.Cards[0])) is { } stop) {", StringComparison.Ordinal)
				&& buyerSrc.Contains("bool buying = On(Bot) && Gate.Open;", StringComparison.Ordinal));
			TimeSpan soon = GamerFarm.Modules.CardBuyer.PhoneGap(TimeSpan.FromMinutes(5)), later = GamerFarm.Modules.CardBuyer.PhoneGap(TimeSpan.FromHours(1)),
				last = GamerFarm.Modules.CardBuyer.PhoneGap(TimeSpan.FromHours(10));
			Check("phone: gentle - about every 2 minutes at first, then every 5, then every 10 to 15",
				(soon >= TimeSpan.FromSeconds(100)) && (soon <= TimeSpan.FromSeconds(140)) && (later >= TimeSpan.FromMinutes(4)) && (later <= TimeSpan.FromMinutes(6))
				&& (last >= TimeSpan.FromMinutes(10)) && (last <= TimeSpan.FromMinutes(15)), $"{soon} {later} {last}");

			// ── Steam: too many purchases waiting for a confirmation ──
			var manyBot = NewBot();
			var many = new FakeCardMarket();
			many.Sets[300] = new GamerFarm.Modules.CardSet(300, "Three", ["300-A", "300-B", "300-C", "300-D"], new Dictionary<string, int> { ["300-A"] = 4, ["300-B"] = 4, ["300-C"] = 4, ["300-D"] = 4 });
			many.Held[300] = new() { ["300-A"] = 1 };
			foreach (string c in new[] { "300-B", "300-C", "300-D" }) {
				many.Books[c] = FakeCardMarket.B(4);
			}
			many.Answer = GamerFarm.Modules.BuyResult.Waiting;
			many.AfterBuys = (2, () => many.Answer = GamerFarm.Modules.BuyResult.Refused);
			var manyBuyer = Buyer(manyBot, new ProofMarket(many));
			var manyResult = await manyBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var manyAgain = await manyBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("too many waiting: Steam's no while purchases wait on the phone stops there - nothing more is tried until they're confirmed or let go",
				(many.Bought.Count == 2) && manyResult.Problem.Contains("takes no more purchases", StringComparison.Ordinal) && manyResult.Lasting
				&& (manyBuyer.Ledger.All.Count == 1) && (manyBuyer.Ledger.OnPhone.Count == 1) && manyAgain.Problem.Contains("waiting to be confirmed", StringComparison.Ordinal),
				manyResult.Problem + " / " + manyAgain.Problem + " / " + string.Join(",", many.Bought));
			Check("too many waiting: said once, not as a purchase turned down",
				buyerSrc.Contains("case BuyResult.Refused when TooMany(answer):", StringComparison.Ordinal) && buyerSrc.Contains("if (!_saidTooMany) {", StringComparison.Ordinal)
				&& buyerSrc.Contains("\"without confirmation\"", StringComparison.Ordinal));
			Check("log: a purchase says the card, the game and the price - \"bought Apex Scientist (Starbound) · 0.04 CAD\"",
				(new GamerFarm.Core.Said("bought {0} ({1}) · {2}", "Apex Scientist", "Starbound", GamerFarm.Modules.BuyPlan.Money(4, 20)).ToEnglish() == "bought Apex Scientist (Starbound) · 0.04 CAD")
				&& !buyerSrc.Contains("\"bought {0} · {1} · {2}\"", StringComparison.Ordinal));

			// ── gems never lose money ──
			const uint G = 999_123;
			DateTime now = DateTime.UtcNow;
			GamerFarm.Core.SpareDecision Decide(GamerFarm.Core.SpareRules rules, int lowest, int? median, int? gems, int? sack, bool marketable = true) {
				List<GamerFarm.Core.SpareItem> items = [.. new ulong[] { 1, 2 }.Select(id => new GamerFarm.Core.SpareItem(id, G, GamerFarm.Core.SpareKind.Card, $"{G}-Card", "Card", true, marketable, 1, 2, 0))];
				var plan = GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
					Items = items,
					Badges = new GamerFarm.Core.SpareBadges(new Dictionary<uint, int> { [G] = 5 }, []),
					Rules = rules,
					Received = _ => now.AddDays(-30),
					Price = _ => new GamerFarm.Core.MarketPrice(lowest, now.AddMinutes(-1), median, 20),
					Sack = sack is int s ? new GamerFarm.Core.MarketPrice(s, now.AddMinutes(-1)) : null,
					GemValue = _ => gems,
					Currency = 20,
					Now = now
				});
				return plan.Decisions.Single(static d => d.Verdict != GamerFarm.Core.SpareVerdict.NotSpare);
			}
			var best = new GamerFarm.Core.SpareRules { On = true };
			// Sold for 0.10: listed at 0.09, you get 0.07. 40 gems are worth 40 x sack / 1000.
			var paysMore = Decide(best, 10, 10, 40, 150);       // gems 0.06
			var paysSame = Decide(best, 10, 10, 40, 175);       // gems 0.07
			Check("gems rule: sold only when selling pays at least a cent more than the gems - 0.07 against gems worth 0.06 is sold, against 0.07 it's gems",
				(paysMore.Verdict == GamerFarm.Core.SpareVerdict.Sell) && (paysSame.Verdict == GamerFarm.Core.SpareVerdict.Gems)
				&& paysSame.Why.ToEnglish().Contains("selling would pay 0.07 CAD", StringComparison.Ordinal),
				paysMore.Why.ToEnglish() + " / " + paysSame.Why.ToEnglish());
			var marginHigh = Decide(best with { MarginPct = 500 }, 10, 10, 40, 175);
			var marginNone = Decide(best with { MarginPct = 0 }, 10, 10, 40, 150);
			Check("gems rule: the old margin setting can't change it either way",
				(marginHigh.Verdict == GamerFarm.Core.SpareVerdict.Gems) && (marginNone.Verdict == GamerFarm.Core.SpareVerdict.Sell));
			// Sold for 0.05: listed at 0.04, you get 0.02 - under a 0.05 minimum.
			var minimum = best with { MinSaleCents = 5 };
			var underMinCheapGems = Decide(minimum, 5, 5, 40, 25);   // gems 0.01
			var underMinDearGems = Decide(minimum, 5, 5, 40, 38);    // gems 0.0152
			Check("gems rule: under the minimum sale, gems worth less than the sale less a cent are never made - it's sold; worth more, gems",
				(underMinCheapGems.Verdict == GamerFarm.Core.SpareVerdict.Sell) && (underMinCheapGems.ReceiveCents == 2) && (underMinDearGems.Verdict == GamerFarm.Core.SpareVerdict.Gems),
				underMinCheapGems.Why.ToEnglish() + " / " + underMinDearGems.Why.ToEnglish());
			var gemsOnly = best with { Action = 1 };
			var onlyLoses = Decide(gemsOnly, 10, 10, 40, 50);        // gems 0.02, selling 0.07
			var onlyWins = Decide(gemsOnly, 10, 10, 40, 300);        // gems 0.12
			var onlyUnknown = Decide(gemsOnly, 10, 10, 40, null);
			Check("gems rule: gems only - never gems worth less than selling pays (kept instead), gems when they're worth it, and it waits for the price of gems",
				(onlyLoses.Verdict == GamerFarm.Core.SpareVerdict.Keep) && (onlyWins.Verdict == GamerFarm.Core.SpareVerdict.Gems) && (onlyUnknown.Verdict == GamerFarm.Core.SpareVerdict.Unpriced),
				onlyLoses.Why.ToEnglish());
			var unmarketable = Decide(best, 10, 10, 40, null, marketable: false);
			var nobodyLately = Decide(best, 0, 20, 40, 300);         // nobody lists it; it sold for 0.20 lately (you'd get 0.17), gems 0.12
			var nobodyCheap = Decide(best, 0, 5, 40, 300);           // sold for 0.05 lately (0.03), gems 0.12
			var nobodyEver = Decide(best, 0, null, 40, 300);
			Check("gems rule: what can't be sold becomes gems; nobody listing it but a sale lately that pays more than the gems - kept",
				(unmarketable.Verdict == GamerFarm.Core.SpareVerdict.Gems) && (nobodyLately.Verdict == GamerFarm.Core.SpareVerdict.Keep)
				&& (nobodyCheap.Verdict == GamerFarm.Core.SpareVerdict.Gems) && (nobodyEver.Verdict == GamerFarm.Core.SpareVerdict.Gems),
				$"{unmarketable.Verdict} {nobodyLately.Verdict} {nobodyCheap.Verdict} {nobodyEver.Verdict}");
			Check("gems rule: the settings say it plainly",
				GamerFarm.Config.Settings.FindBot("SpareAction")!.Tooltip.Contains("at least 0.01 more", StringComparison.Ordinal)
				&& GamerFarm.Config.Settings.FindBot("SpareGemMarginPct")!.Tooltip.Contains("at least 0.01 more", StringComparison.Ordinal)
				&& GamerFarm.Config.Settings.FindBot("SpareMinSale")!.Tooltip.Contains("never", StringComparison.Ordinal));

			// ── spare items keep to settings changed while a look runs ──
			var sb = NewBot(new GamerFarm.Config.BotConfig { CraftBadges = true, SpareMaxPrice = 1f });
			GamerFarm.Core.Switches.Set(sb, GamerFarm.Core.Switches.Spare, true);
			GamerFarm.Core.SpareItem Item(ulong id, uint game) => new(id, game, GamerFarm.Core.SpareKind.Card, $"{game}-Card {id}", $"Card {id}", true, true, 1, 2, 0);
			bool okAtStart = GamerFarm.Core.SpareRun.StillOk(sb, Item(1, 777), 10) == null;
			sb.Cfg.SpareKeepGames = [777];
			var keptNow = GamerFarm.Core.SpareRun.StillOk(sb, Item(1, 777), 10);
			sb.Cfg.SpareKeepItems = "Card 2";
			var keptName = GamerFarm.Core.SpareRun.StillOk(sb, Item(2, 778), 10);
			sb.Cfg.SpareMaxPrice = 0.05f;
			var dearNow = GamerFarm.Core.SpareRun.StillOk(sb, Item(3, 779), 10);
			GamerFarm.Core.Switches.Set(sb, GamerFarm.Core.Switches.Spare, false);
			var offNow = GamerFarm.Core.SpareRun.StillOk(sb, Item(4, 780), 1);
			Check("settings changed mid-look: the keep list (games and names), the price limit and the switch as they are now",
				okAtStart && keptNow is { All: false } && keptNow.Value.Why.ToEnglish().Contains("keep list", StringComparison.Ordinal) && keptName is { All: false }
				&& dearNow is { All: false } && dearNow.Value.Why.ToEnglish().Contains("over your price limit now", StringComparison.Ordinal)
				&& offNow is { All: true } && offNow.Value.Why.ToEnglish().Contains("turned off", StringComparison.Ordinal));

			var lb = NewBot(new GamerFarm.Config.BotConfig { CraftBadges = true, SpareMaxPrice = 1f });
			GamerFarm.Core.Switches.Set(lb, GamerFarm.Core.Switches.Spare, true);
			List<GamerFarm.Core.SpareDecision> sales = [.. new (ulong Id, uint Game)[] { (1, 777), (2, 778), (3, 779) }.Select(p =>
				new GamerFarm.Core.SpareDecision(Item(p.Id, p.Game), GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("x"), 10, 0, 9, 7))];
			List<GamerFarm.Core.Seller.Offer> offers = [.. sales.Select(static d => new GamerFarm.Core.Seller.Offer(d.Item.AssetId, "Game", d.Item.Name, d.PriceCents, d.ListCents, d.ReceiveCents, d.Item.Hash))];
			List<int> limits = [];
			GamerFarm.Core.Seller.Reprice reprice = GamerFarm.Core.SpareRun.Guarded(lb, sales, rules => (offer, _) => {
				limits.Add(rules.MaxPriceCents);
				return Task.FromResult<(GamerFarm.Core.Seller.Offer?, GamerFarm.Core.Said)>((offer, default));
			});
			List<ulong> posted = [];
			var listedRun = await GamerFarm.Core.Seller.ListEachAsync(offers, () => GamerFarm.Core.SpareRun.Halted(lb), reprice, (o, _) => {
				posted.Add(o.AssetId);
				if (posted.Count == 1) {
					lb.Cfg.SpareKeepGames = [778];   // the owner changes things while it lists
					lb.Cfg.SpareMaxPrice = 0.5f;
				}
				return Task.FromResult((true, (string?) null));
			}, static _ => Task.CompletedTask, CancellationToken.None);
			Check("settings changed between the plan and the listing: a game put on the keep list isn't listed, and the next listing uses the new price limit",
				posted.SequenceEqual([1ul, 3ul]) && (listedRun.Kept.Single().Offer.AssetId == 2) && listedRun.Kept[0].Why.ToEnglish().Contains("keep list", StringComparison.Ordinal)
				&& limits.SequenceEqual([100, 50]),
				$"{string.Join(",", posted)} {string.Join(",", limits)}");
			lb.Cfg.SpareKeepGames = [];
			posted.Clear();
			var offRun = await GamerFarm.Core.Seller.ListEachAsync(offers, () => GamerFarm.Core.SpareRun.Hold(GamerFarm.Core.SpareLedger.Load(lb.Name), lb.Name) ?? GamerFarm.Core.SpareRun.Halted(lb), reprice, (o, _) => {
				posted.Add(o.AssetId);
				GamerFarm.Core.Switches.Set(lb, GamerFarm.Core.Switches.Spare, false);   // 'spare off' while it lists
				return Task.FromResult((true, (string?) null));
			}, static _ => Task.CompletedTask, CancellationToken.None);
			Check("settings changed between the plan and the listing: Spare items turned off - nothing more is listed",
				posted.SequenceEqual([1ul]) && (offRun.Stopped?.ToEnglish().Contains("turned off", StringComparison.Ordinal) == true));
			string spareSteamSrc = Src("src/GamerFarm/Core/SpareSteam.cs");
			Check("settings changed mid-look: the real listing and every send check them right then",
				spareSteamSrc.Contains("SpareRun.Guarded(bot, items, rules => SpareRun.Repricer(items, rules,", StringComparison.Ordinal)
				&& spareSteamSrc.Contains("?? SpareRun.Halted(bot)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/SpareRun.cs").Contains("&& ledger.Approved && steam.MayAct && !steam.Held && (steam.StillOk(item, 0) is null);", StringComparison.Ordinal));

			var gb = NewBot(new GamerFarm.Config.BotConfig { CraftBadges = true, SpareMaxPrice = 1f });
			GamerFarm.Core.Switches.Set(gb, GamerFarm.Core.Switches.Spare, true);
			var grind = new GuardedSpareSteam(gb);
			int pauses = 0;
			grind.OnPause = () => {
				if (++pauses == 1) {
					gb.Cfg.SpareKeepGames = [778];
				}
			};
			var gemsPlan = new GamerFarm.Core.SparePlan([.. new (ulong Id, uint Game)[] { (1, 777), (2, 778), (3, 779) }.Select(p =>
				new GamerFarm.Core.SpareDecision(Item(p.Id, p.Game), GamerFarm.Core.SpareVerdict.Gems, new GamerFarm.Core.Said("x"), 10, 40))]);
			var gemsLedger = GamerFarm.Core.SpareLedger.Load(gb.Name);
			var gemsRun = await GamerFarm.Core.SpareRun.ActAsync(gemsPlan, new GamerFarm.Core.SpareRules { On = true, PerRun = 10, DailyItems = 10, DailyValueCents = 1000 },
				gemsLedger, grind, gb.Name, static () => DateTime.Now, CancellationToken.None);
			Check("settings changed between the plan and turning into gems: a game put on the keep list is skipped, the rest go, and it isn't counted",
				grind.Ground.SequenceEqual([1ul, 3ul]) && (gemsRun.GemItems == 2) && (gemsLedger.DoneItems == 2), string.Join(",", grind.Ground));
		} finally {
			foreach (var b in bots) {
				await b.DisposeAsync();
			}

			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Core.SpareLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);

			TestTemp.Gone(root);   // tried again while a late write lets go (slow Macs)
		}
	}
}

/// <summary>A pretend market web session that notes the page each read is asked from, around <see cref="FakeMarketWeb"/>.</summary>
sealed class PageMarketWeb(FakeMarketWeb inner) : GamerFarm.Core.IMarketWeb {
	public List<string> Referers { get; } = [];
	public Task<string?> GetAsync(Uri url, CancellationToken ct) => inner.GetAsync(url, ct);

	public Task<string?> GetFromAsync(Uri url, Uri referer, CancellationToken ct) {
		Referers.Add(referer.ToString());
		return inner.GetAsync(url, ct);
	}

	public Task<(string? Body, bool Sent)> PostAsync(Uri url, Dictionary<string, string> form, Uri? referer, CancellationToken ct) => inner.PostAsync(url, form, referer, ct);
	public string SessionId => inner.SessionId;
	public bool CanConfirm => inner.CanConfirm;
	public Task<(bool Ok, IReadOnlyList<GamerFarm.Core.Confirmations.Item> Items)> ConfirmationsAsync(CancellationToken ct) => inner.ConfirmationsAsync(ct);
	public Task<bool> ActAsync(GamerFarm.Core.Confirmations.Item item, bool accept, CancellationToken ct) => inner.ActAsync(item, accept, ct);
	public Task DelayAsync(TimeSpan wait, CancellationToken ct) => inner.DelayAsync(wait, ct);
}

/// <summary>A pretend card market with an inventory to see cards arrive in, around <see cref="FakeCardMarket"/>.</summary>
sealed class ProofMarket(FakeCardMarket inner) : GamerFarm.Modules.ICardMarket {
	public FakeCardMarket Inner => inner;

	/// <summary>The copies held of each card, by market name (null: the inventory can't be read).</summary>
	public Dictionary<string, List<string>>? Assets { get; set; } = [];

	/// <summary>How many times the inventory was read fresh.</summary>
	public int FreshReads { get; private set; }

	public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>?> AssetsAsync(bool fresh, CancellationToken ct) {
		if (fresh) {
			FreshReads++;
		}

		return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>?>(Assets?.ToDictionary(static a => a.Key, static a => (IReadOnlyList<string>) [.. a.Value], StringComparer.Ordinal));
	}

	public Task<GamerFarm.Modules.CardMarket.Wallet?> WalletAsync(CancellationToken ct) => inner.WalletAsync(ct);
	public Task<IReadOnlyDictionary<uint, int>?> BadgeLevelsAsync(CancellationToken ct) => inner.BadgeLevelsAsync(ct);
	public Task<IReadOnlyDictionary<uint, Dictionary<string, int>>?> CardsAsync(CancellationToken ct) => inner.CardsAsync(ct);
	public Task<GamerFarm.Modules.CardSet?> SetAsync(uint app, CancellationToken ct) => inner.SetAsync(app, ct);
	public Task<IReadOnlyList<uint>?> CheapestGamesAsync(CancellationToken ct) => inner.CheapestGamesAsync(ct);
	public Task<GamerFarm.Modules.CardMarket.Book?> BookAsync(string hash, CancellationToken ct) => inner.BookAsync(hash, ct);
	public Task<GamerFarm.Modules.BuyAnswer> BuyAsync(GamerFarm.Modules.BuyOrder order, Action<string>? placed, CancellationToken ct) => inner.BuyAsync(order, placed, ct);
	public Task<GamerFarm.Modules.BuyAnswer> CheckOrderAsync(string orderId, long price, string hash, CancellationToken ct) => inner.CheckOrderAsync(orderId, price, hash, ct);
	public Task<GamerFarm.Modules.BuyAnswer> ResumeAsync(GamerFarm.Modules.BuyOrder order, string confirmation, Action<string>? placed, CancellationToken ct) => inner.ResumeAsync(order, confirmation, placed, ct);
	public Task<GamerFarm.Core.MarketQuote?> QuoteAsync(string hash, int currency, CancellationToken ct) => inner.QuoteAsync(hash, currency, ct);
}

/// <summary>A pretend Steam for spare items that asks the real settings check before each item (<see cref="GamerFarm.Core.SpareRun.StillOk"/>).</summary>
sealed class GuardedSpareSteam(GamerFarm.Core.Bot bot) : GamerFarm.Core.ISpareSteam {
	public List<ulong> Ground { get; } = [];

	/// <summary>Done at each wait between items - the owner changing a setting while the look runs.</summary>
	public Action? OnPause { get; set; }

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(40);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) {
		Ground.Add(item.AssetId);
		return Task.FromResult((true, expected, (string?) null));
	}

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) => Task.FromResult((0, ""));
	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((true, (string?) null));
	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));
	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");
	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) {
	}

	public Task<bool> PauseAsync(CancellationToken ct) {
		OnPause?.Invoke();
		return Task.FromResult(true);
	}

	public (GamerFarm.Core.Said Why, bool All)? StillOk(GamerFarm.Core.SpareItem item, int worthCents) => GamerFarm.Core.SpareRun.StillOk(bot, item, worthCents);
}

/// <summary>1.8.2: copying one account's settings onto another - what's never copied, the switches left off, the mode, Add account and 'copy settings'. Fakes only.</summary>
static class CopySettingsChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o);
		string Shown(GamerFarm.Config.BotConfig c, string n) => GamerFarm.Config.Settings.Show(c, GamerFarm.Config.Settings.FindBot(n)!);
		bool Same(object? a, object? b) => Json(a!) == Json(b!);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-copyset-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		List<GamerFarm.Core.Bot> made = [];
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var managed = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;

		// Never started, never signed in: only its settings, on disk as an added account's are.
		GamerFarm.Core.Bot NewBot(string name, GamerFarm.Config.BotConfig cfg, ulong id) {
			var bot = new GamerFarm.Core.Bot(name, cfg);
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(bot, id);
			made.Add(bot);
			managed[name] = bot;
			GamerFarm.Config.ConfigStore.SaveBot(name, cfg);
			return bot;
		}

		var all = GamerFarm.Core.Switches.All;
		bool On(GamerFarm.Config.BotConfig c, string s) => (bool) typeof(GamerFarm.Config.BotConfig).GetProperty(s)!.GetValue(c)!;

		try {
			// ── what belongs to one account alone is never copied ──
			const ulong NewTwoId = 76561198000000002UL;
			var src = new GamerFarm.Config.BotConfig {
				SteamLogin = "src_login", SteamPassword = "src-pass", SignInWithQr = true, SteamParentalCode = "1234",
				SharedSecret = "c2VjcmV0c2VjcmV0c2VjcmV0", IdentitySecret = "aWRlbnRpdHk=", AccountProxy = "http://10.0.0.1:8080",
				AccountProxyUsername = "srcuser", AccountProxyPassword = "srcproxypw", MachineName = "SRC-PC", Notes = "the source", LogColour = 3,
				Enabled = false, StartPaused = true, IUseThisAccount = true, TradeMasterToken = "srcTok1",
				IdleGames = [440, 570], CustomGameName = "nocat.lol", FarmingOrder = 2, HoursUntilCardDrops = 2, WeekdayHours = 4, DiscoveryQueue = 2,
				AutoTradeWith = "cp-new2:to, old", TradeMasters = "76561198000000777, 76561198000000002", SpareGemsSendTo = "cp-new2", BoosterSendTo = "old",
				AchievementDlcLeft = new() { [440] = "x" }
			};
			var dst = new GamerFarm.Config.BotConfig { SteamLogin = "dst_login", Notes = "the target", LogColour = 5, MachineName = "DST-PC", TradeMasterToken = "dstTok" };
			string srcWas = Json(src), dstWas = Json(dst);
			var plan = GamerFarm.Core.SettingsCopy.Build(src, dst, "cp-new2", NewTwoId);
			var never = GamerFarm.Core.SettingsCopy.NeverCopied;

			Check("copy settings: the per-account list is the sign-in, the authenticator, the proxy, the device name, notes, log colour, running, signing in yourself and the trade token",
				never.Order().SequenceEqual(new[] { "AccountProxy", "AccountProxyPassword", "AccountProxyUsername", "Enabled", "IdentitySecret", "IUseThisAccount", "LogColour",
					"MachineName", "Notes", "SharedSecret", "SignInWithQr", "StartPaused", "SteamLogin", "SteamParentalCode", "SteamPassword", "TradeMasterToken" }.Order()),
				string.Join(", ", never));
			Check("copy settings: every secret setting is on the never-copied list", GamerFarm.Config.Settings.Bot
				.Where(static d => d.Kind == GamerFarm.Config.SettingKind.Secret).All(d => never.Contains(d.Name)));
			List<string> leaked = [.. never.Where(n => !Same(GamerFarm.Config.Settings.Read(plan.Result, n), GamerFarm.Config.Settings.Read(dst, n)))];
			Check("copy settings: none of them comes across - the account keeps its own", plan.Error == null && leaked.Count == 0, string.Join(", ", leaked));
			Check("copy settings: the games left alone for achievements ('dlc leave') are the account's own too", plan.Result.AchievementDlcLeft.Count == 0);
			List<string> missed = [.. GamerFarm.Config.Settings.Bot
				.Where(d => GamerFarm.Core.SettingsCopy.Copied(d) && !GamerFarm.Core.SettingsCopy.NamesAccounts.Contains(d.Name))
				.Where(d => Shown(plan.Result, d.Name) != Shown(src, d.Name)).Select(static d => d.Name)];
			Check("copy settings: every other setting comes across as the source has it", missed.Count == 0 && plan.Result.IdleGames.SequenceEqual([440u, 570u])
				&& (plan.Result.CustomGameName == "nocat.lol") && (plan.Result.DiscoveryQueue == 2), string.Join(", ", missed));
			Check("copy settings: who it trades with, your own accounts and where it sends items are the account's own - never copied, so nothing to take itself out of",
				(plan.Result.AutoTradeWith == "") && (plan.Result.TradeMasters == "") && (plan.Result.SpareGemsSendTo == "")
				&& (plan.Result.BoosterSendTo == "") && (plan.Cleared.Count == 0),
				$"{plan.Result.AutoTradeWith} | {plan.Result.TradeMasters} | {string.Join(",", plan.Cleared)}");
			Check("copy settings: working it out changes neither account, and shares no list with the source",
				(Json(src) == srcWas) && (Json(dst) == dstWas) && !ReferenceEquals(plan.Result.IdleGames, src.IdleGames));
			Check("copy settings: each change says what it was and what it becomes", plan.Changes.Any(static c => (c.Name == "DiscoveryQueue") && c.AfterText.StartsWith("2", StringComparison.Ordinal))
				&& plan.Changes.All(c => !never.Contains(c.Name)), string.Join(", ", plan.Changes.Select(static c => c.Name)));

			// ── the switches turned on after a preview: never copied, always off on the account copied to ──
			var a = NewBot("cp-src", new GamerFarm.Config.BotConfig { SteamLogin = "a_login", IdleGames = [730], CustomGameName = "x", DiscoveryQueue = 2, CraftBadges = true }, 76561198000000101UL);
			var b = NewBot("cp-dst", new GamerFarm.Config.BotConfig { SteamLogin = "b_login", Notes = "keep me" }, 76561198000000102UL);

			foreach (var k in all) {
				GamerFarm.Core.Switches.Set(a, k.Setting, true);
			}

			GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Spare, true);   // the target's own, given on it
			string aWas = Json(a.Cfg);
			long seq = GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;
			var done = GamerFarm.Core.SettingsCopy.Copy(a, b);
			Check("go-aheads: all five on in the source - after the copy every one is off on the target, setting and go-ahead",
				done.Plan.Error == null && done.Saved && all.All(k => !On(b.Cfg, k.Setting) && !GamerFarm.Core.Switches.IsOn(b, k.Setting)),
				string.Join(", ", all.Where(k => GamerFarm.Core.Switches.IsOn(b, k.Setting)).Select(static k => k.Setting)));
			Check("go-aheads: the five are listed to turn on yourself, and the target's own spare items as going off",
				done.Plan.LeftOff.SequenceEqual(all.Select(static k => k.Setting)) && done.Plan.TurnedOff.SequenceEqual(["SpareItems"]));
			Check("go-aheads: the source keeps all five on, its settings untouched", all.All(k => GamerFarm.Core.Switches.IsOn(a, k.Setting)) && (Json(a.Cfg) == aWas));
			Check("go-aheads: the rest came across and was saved - the target's own notes and login kept",
				b.Cfg.IdleGames.SequenceEqual([730u]) && (b.Cfg.DiscoveryQueue == 2) && b.Cfg.CraftBadges && (b.Cfg.Notes == "keep me") && (b.Cfg.SteamLogin == "b_login")
				&& File.ReadAllText(Path.Combine(root, "config", "cp-dst.json")).Contains("\"DiscoveryQueue\": 2", StringComparison.Ordinal));
			Check("go-aheads: turning one on from the settings file alone can't happen - a copy's on stays off after the settings are settled",
				!GamerFarm.Core.Switches.Settle(b.Cfg, b.Name) && all.All(k => !GamerFarm.Core.Switches.IsOn(b, k.Setting)));
			var logged = GamerFarm.Log.Since(seq).Where(static e => e.Source == "cp-dst").Select(static e => e.Said.ToEnglish()).ToList();
			Check("go-aheads: logged plainly on the target", logged.Contains("settings copied from cp-src · 5 switches left off for you to turn on"), string.Join(" | ", logged));
			Check("go-aheads: the log line has one for one switch and none without",
				Src("src/GamerFarm/Core/SettingsCopy.cs").Contains("\"settings copied from {0} · 1 switch left off for you to turn on\"", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Core/SettingsCopy.cs").Contains("0 => new Said(\"settings copied from {0}\", from)", StringComparison.Ordinal));

			// ── human mode and robots ──
			var human = new GamerFarm.Config.BotConfig { LegitMode = true, GameWeights = "730:70, 440:30", LegitBackup = "IdleGames=440", OpenBoosterPacks = 1, AchievementSkipMultiplayer = true };
			var h1 = GamerFarm.Core.SettingsCopy.Build(human, new GamerFarm.Config.BotConfig { IdleGames = [570] }, "cp-r", 0).Result;
			Check("human mode: a human-mode source onto a robot - it stays a robot (its own mode), with the source's robot games from its stash",
				!h1.LegitMode && h1.IdleGames.SequenceEqual([440u]) && (h1.LegitBackup == "") && !h1.AchievementSkipMultiplayer && (h1.OpenBoosterPacks == 1),
				$"{string.Join(",", h1.IdleGames)} | {h1.LegitBackup} | {h1.OpenBoosterPacks}");
			var robot = new GamerFarm.Config.BotConfig { IdleGames = [440, 730], CustomGameName = "nocat.lol", OpenBoosterPacks = 1 };
			var mine = new GamerFarm.Config.BotConfig { LegitMode = true, IUseThisAccount = true, LegitBackup = "IdleGames=999", GameWeights = "730:100" };
			var h2 = GamerFarm.Core.SettingsCopy.Build(robot, mine, "cp-mine", 0).Result;
			Check("human mode: a robot copied onto your own human-mode account stays human-mode - the robot's games become its weights, as a save switching it does - and you still sign into it yourself",
				h2.LegitMode && h2.IUseThisAccount && (h2.IdleGames.Count == 0) && (h2.GameWeights == "440:70, 730:30") && (h2.LegitBackup == "IdleGames=440,730|OpenBoosterPacks=1")
				&& h2.AchievementSkipMultiplayer && (h2.OpenBoosterPacks == 0),
				$"{h2.GameWeights} | {h2.LegitBackup}");
			var h3 = GamerFarm.Core.SettingsCopy.Build(robot, new GamerFarm.Config.BotConfig(), "cp-h", 0, human: true).Result;
			var asSaved = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>(Json(robot))!;
			asSaved.LegitMode = true;
			GamerFarm.Config.Settings.ApplyLegitMode(asSaved, false);
			Check("human mode: human picked as well - switched the way a save switching it does (games to the weights, the stash, multiplayer skipped, packs held)",
				h3.LegitMode && (h3.IdleGames.Count == 0) && (h3.GameWeights == asSaved.GameWeights) && (h3.GameWeights == "440:70, 730:30")
				&& (h3.LegitBackup == "IdleGames=440,730|OpenBoosterPacks=1") && h3.AchievementSkipMultiplayer && (h3.OpenBoosterPacks == 0), $"{h3.GameWeights} | {h3.LegitBackup}");
			var packsBack = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>(Json(asSaved))!;
			packsBack.LegitMode = false;
			GamerFarm.Config.Settings.ApplyLegitMode(packsBack, true);
			Check("human mode: switched off again, booster packs go back to what they were", (packsBack.OpenBoosterPacks == 1) && packsBack.IdleGames.SequenceEqual([440u, 730u]) && (packsBack.LegitBackup == ""), $"{packsBack.OpenBoosterPacks} | {packsBack.LegitBackup}");
			var h4 = GamerFarm.Core.SettingsCopy.Build(human, new GamerFarm.Config.BotConfig(), "cp-h2", 0, human: false).Result;
			Check("human mode: robot picked for a human-mode source - its robot games come back from the stash",
				!h4.LegitMode && h4.IdleGames.SequenceEqual([440u]) && (h4.LegitBackup == "") && !h4.AchievementSkipMultiplayer);
			var joins = GamerFarm.Core.SettingsCopy.Build(new GamerFarm.Config.BotConfig { JoinGroup = true }, new GamerFarm.Config.BotConfig { LegitMode = true, JoinGroup = false }, "cp-j", 0).Result;
			Check("human mode: a robot's \"join the shared groups\" doesn't come across onto a human-mode account", joins.LegitMode && !joins.JoinGroup);
			var instant = new GamerFarm.Config.BotConfig { TradeDelayMinMinutes = 0, TradeDelayMaxMinutes = 0, AutoReplyDelaySeconds = 0, GiftDelayMinMinutes = 1, GiftDelayMaxMinutes = 3 };
			instant.LegitMode = true;
			GamerFarm.Config.Settings.ApplyLegitMode(instant, false);
			bool raised = (instant.TradeDelayMinMinutes == 2) && (instant.TradeDelayMaxMinutes == 15) && (instant.AutoReplyDelaySeconds == 20) && (instant.GiftDelayMaxMinutes == 3);
			instant.LegitMode = false;
			GamerFarm.Config.Settings.ApplyLegitMode(instant, true);
			Check("human mode: reaction waits at 0 get their defaults while it's on, and go back to 0 when it's off",
				raised && (instant.TradeDelayMinMinutes == 0) && (instant.TradeDelayMaxMinutes == 0) && (instant.AutoReplyDelaySeconds == 0) && (instant.GiftDelayMinMinutes == 1)
				&& (instant.GiftDelayMaxMinutes == 3) && (instant.LegitBackup == ""), $"{instant.TradeDelayMinMinutes}-{instant.TradeDelayMaxMinutes} {instant.AutoReplyDelaySeconds}");
			var bad = new GamerFarm.Config.BotConfig { WeekdayHours = 999, BreakMinMinutes = 40, BreakMaxMinutes = 5 };
			var badWas = Json(bad);
			var h5 = GamerFarm.Core.SettingsCopy.Build(bad, new GamerFarm.Config.BotConfig(), "cp-bad", 0);
			Check("checked like a save: a number out of range goes back to its default, a longest below its shortest is put right, and it says so",
				h5.Error == null && (h5.Result.WeekdayHours == new GamerFarm.Config.BotConfig().WeekdayHours) && (h5.Result.BreakMaxMinutes >= h5.Result.BreakMinMinutes)
				&& (h5.Adjusted.Count >= 2) && (Json(bad) == badWas), string.Join(" | ", h5.Adjusted));

			// ── adding an account with "Copy settings from" ──
			var stale = GamerFarm.Core.SpareLedger.Load("cp-new3");
			stale.Approved = true;   // left behind by an account of the same name removed earlier
			stale.Save();
			var n3 = Commands.AddConfig(mgr, "cp-new3", ["cp-new3", "new3_login", "from", "cp-src"]);
			Check("add from: 'add cp-new3 new3_login from cp-src' - its own login, the source's settings, the source's mode",
				n3.Wrong == null && (n3.Cfg!.SteamLogin == "new3_login") && n3.Cfg.IdleGames.SequenceEqual([730u]) && (n3.Cfg.DiscoveryQueue == 2) && !n3.Cfg.LegitMode
				&& n3.Cfg.Enabled && (n3.CopiedFrom == "cp-src"), n3.Wrong ?? "");
			Check("add from: every switch with a go-ahead off, and a go-ahead left under its name from before cleared",
				all.All(k => !On(n3.Cfg!, k.Setting)) && !GamerFarm.Core.SpareLedger.Load("cp-new3").Approved && (n3.Copied!.LeftOff.Count == 5));
			Check("add from: nothing is added or saved until it's added", !File.Exists(Path.Combine(root, "config", "cp-new3.json")) && (mgr.Get("cp-new3") == null));
			var n4 = Commands.AddConfig(mgr, "cp-new4", ["cp-new4", "login4", "from", "cp-src", "human"]);
			Check("add from: 'human' as well, in either order - human mode, the source's games moved into its weights",
				n4.Wrong == null && n4.Cfg!.LegitMode && (n4.Cfg.IdleGames.Count == 0) && (n4.Cfg.GameWeights == "730:70"), n4.Cfg?.GameWeights ?? n4.Wrong ?? "");
			var qr = Commands.AddConfig(mgr, "cp-qr", ["cp-qr", "qr", "robot", "from", "cp-src"]);
			Check("add from: a QR sign-in keeps signing in by QR", qr.Wrong == null && qr.Cfg!.SignInWithQr && (qr.Cfg.SteamLogin == "cp-qr") && (qr.Cfg.IdleGames.Count == 1));
			Check("add from: an account that isn't there is refused, by name", Commands.AddConfig(mgr, "cp-x", ["cp-x", "l", "from", "nobody"]).Wrong?.Contains("nobody", StringComparison.Ordinal) == true);
			Check("add from: 'from' with no account says what goes there", Commands.AddConfig(mgr, "cp-x", ["cp-x", "l", "from"]).Wrong?.Contains("from <account>", StringComparison.Ordinal) == true);
			var plain = Commands.AddConfig(mgr, "cp-p", ["cp-p", "l", "human"]);
			Check("add from: without it an account starts as before - the defaults, human or robot as asked",
				plain.Wrong == null && plain.Cfg!.LegitMode && (plain.Copied == null) && (plain.Cfg.IdleGames.Count == 0) && (plain.Cfg.DiscoveryQueue == 1));
			Check("add from: a word that's neither is still refused", Commands.AddConfig(mgr, "cp-p", ["cp-p", "l", "maybe"]).Wrong?.Contains("'human'", StringComparison.Ordinal) == true);
			Check("add from: the log shows 'from' and the account, and still hides a password typed on the end",
				(Commands.LineForLog("add cp-new3 new3_login robot from cp-src") == "add cp-new3 new3_login robot from cp-src")
				&& !Commands.LineForLog("add cp-n l hunter2pass").Contains("hunter2pass", StringComparison.Ordinal));
			var web = GamerFarm.Core.SettingsCopy.ForNewAccount(a, new GamerFarm.Config.BotConfig { SteamLogin = "web_login" }, "cp-web", false);
			Check("add from on the dashboard: the source's settings on a new account's sign-in, its mode as picked",
				web.Error == null && (web.Result.SteamLogin == "web_login") && web.Result.IdleGames.SequenceEqual([730u]) && !web.Result.LegitMode && all.All(k => !On(web.Result, k.Setting)));
			string host = Src("src/GamerFarm/Web/WebHost.cs");
			string add = host[host.IndexOf("app.MapPost(\"/api/bots\", ", StringComparison.Ordinal)..];
			add = add[..add.IndexOf("app.MapDelete(", StringComparison.Ordinal)];
			string page = Src("src/GamerFarm/wwwroot/app.js");
			Check("add from on the dashboard: Add account sends the pick, and the server copies, settles the switches and logs it",
				add.Contains("SettingsCopy.ForNewAccount(source, cfg, body.Name, body.Human)", StringComparison.Ordinal) && add.Contains("Switches.Settle(cfg, body.Name);", StringComparison.Ordinal)
				&& add.Contains("SettingsCopy.LogCopied(", StringComparison.Ordinal) && page.Contains("CopyFrom: ($('a-copy') && $('a-copy').value) || ''", StringComparison.Ordinal)
				&& page.Contains("${copySourcePick()}", StringComparison.Ordinal));

			// ── 'copy settings <from> <to>': the preview, then the copy ──
			var c2 = NewBot("cp-c2", new GamerFarm.Config.BotConfig { SteamLogin = "c2_login", IdleGames = [10], Notes = "c2 notes" }, 76561198000000202UL);
			string c2Was = Json(c2.Cfg);
			string preview = await Commands.RunAsync(mgr, "copy settings cp-src cp-c2");
			Check("copy command: the preview lists each change, what stays off, what's never copied, and the word that copies",
				preview.Contains("Copying cp-src's settings onto cp-c2 changes", StringComparison.Ordinal) && preview.Contains("Games to idle: 10 -> 730", StringComparison.Ordinal)
				&& preview.Contains("Spare items stays off on cp-c2: turn it on yourself after its preview ('spare on cp-c2'", StringComparison.Ordinal)
				&& preview.Contains("Never copied:", StringComparison.Ordinal) && preview.Contains("cp-src's settings stay as they are.", StringComparison.Ordinal)
				&& preview.Contains("To copy them, type: copy settings cp-src cp-c2 yes", StringComparison.Ordinal), preview);
			Check("copy command: the preview changes nothing", Json(c2.Cfg) == c2Was);
			string copied = await Commands.RunAsync(mgr, "copy settings cp-src cp-c2 yes");
			Check("copy command: 'yes' copies them and says what to turn on yourself",
				copied.StartsWith("cp-c2: settings copied from cp-src - ", StringComparison.Ordinal) && copied.Contains("Buying cards stays off on cp-c2", StringComparison.Ordinal)
				&& c2.Cfg.IdleGames.SequenceEqual([730u]) && (c2.Cfg.Notes == "c2 notes") && all.All(k => !GamerFarm.Core.Switches.IsOn(c2, k.Setting)), copied);
			string again = await Commands.RunAsync(mgr, "copy cp-src cp-c2");
			Check("copy command: asked again, there's nothing left to copy ('settings' can be left out)",
				again.Contains("cp-c2 already has cp-src's settings", StringComparison.Ordinal) && again.Contains("Nothing to copy.", StringComparison.Ordinal), again);
			Check("copy command: the same account twice, an unknown one, or a word that isn't 'yes' change nothing",
				((await Commands.RunAsync(mgr, "copy settings cp-src cp-src")) == "Pick two different accounts.")
				&& (await Commands.RunAsync(mgr, "copy settings cp-src nobody")).Contains("nobody", StringComparison.Ordinal)
				&& (await Commands.RunAsync(mgr, "copy settings cp-src cp-c2 maybe")).StartsWith("copy settings <from> <to> [yes]", StringComparison.Ordinal));
			Check("copy command: never from Steam chat, as 'set' isn't; listed under Accounts; in the commands page",
				Commands.SteamChatRefuses("copy") && Commands.All.Any(static c => (c.Name == "copy") && (c.Group == "Accounts"))
				&& Src("docs/COMMANDS.md").Contains("copy settings <from> <to> [yes]", StringComparison.Ordinal));
		} finally {
			foreach (var bot in made) {
				await bot.DisposeAsync();
			}

			GamerFarm.Core.CardExchange.Ledger.Reset();
			GamerFarm.Core.SpareLedger.ForgetLoaded();
			GamerFarm.Core.SteamOpenLedger.ForgetLoaded();
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);

			TestTemp.Gone(root);   // tried again while a late write lets go (slow Macs)
		}
	}
}

/// <summary>The shared cheapest-sets list against a pretend gamer.mom: what goes out, what's taken back, when, and the setting.</summary>
static class SetShareChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-setshare-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		string State(string name) => Path.Combine(root, "config", "state", name + "-" + Guid.NewGuid().ToString("N") + ".json");

		try {
			DateTime t0 = new(2026, 10, 19, 6, 0, 0, DateTimeKind.Utc);
			var market = new FakeSetMarket();
			market.AddSet(100, "Cheap", 5, 4, 10);
			market.AddSet(200, "Mid", 6, 7, 12);
			market.AddSet(300, "Big", 16, 1, 10);   // no Steam set has 16 cards: never sent
			var finder = new GamerFarm.Core.SetFinder(State("finder"), market.Get);
			for (int i = 0; i < 8; i++) {
				await finder.BatchAsync(t0.AddMinutes(i), CancellationToken.None);
			}
			DateTime now = t0.AddHours(1);
			var records = finder.Records(now);

			// ── what goes out ──
			var sets = GamerFarm.Core.SetShare.Sets(records, now);
			string body = GamerFarm.Core.SetShare.Body(sets);
			using (var doc = System.Text.Json.JsonDocument.Parse(body)) {
				var r = doc.RootElement;
				var first = r.GetProperty("s")[0];
				Check("set sharing: what goes out - the install's random number, the version and the sets, nothing else",
					r.EnumerateObject().Select(static p => p.Name).SequenceEqual(["id", "v", "s"]) && GamerFarm.Core.UserCount.IsId(r.GetProperty("id").GetString()), body[..Math.Min(200, body.Length)]);
				Check("set sharing: each set as gamer.mom takes it - the game, then each card's name (without '<app>-'), US cents, listings and seconds since it was seen",
					(first[0].GetUInt32() == 100) && (first[1].GetArrayLength() == 5) && (first[1][0][0].GetString() == "Card 1") && (first[1][0][1].GetInt32() == 4)
					&& (first[1][0][2].GetInt32() == 10) && (first[1][0][3].GetInt64() is >= 3000 and <= 3600), first.ToString());
			}
			Check("set sharing: the cheapest first, and never a set Steam couldn't have (16 cards)",
				sets.Select(static s => (uint) s![0]!).SequenceEqual([100u, 200u]), sets.ToJsonString());
			var odd = new List<GamerFarm.Core.SetFinder.SetRecord> {
				new(1, 500, [.. Enumerable.Range(1, 5).Select(i => new GamerFarm.Core.SetFinder.RecordCard($"501-C{i}", 3, 5, now.AddMinutes(-5)))]),   // another game's cards
				new(1, 501, [.. Enumerable.Range(1, 5).Select(i => new GamerFarm.Core.SetFinder.RecordCard($"501-C{i}", 3, i == 1 ? 0 : 5, now.AddMinutes(-5)))]),   // one nobody lists
				new(1, 502, [.. Enumerable.Range(1, 5).Select(i => new GamerFarm.Core.SetFinder.RecordCard($"502-C{i}", 3, 5, now.AddHours(-49)))]),   // too old
				new(1, 503, [.. Enumerable.Range(1, 5).Select(i => new GamerFarm.Core.SetFinder.RecordCard($"503-C{i}", 100_001, 5, now.AddMinutes(-5)))]),
			};
			Check("set sharing: a set with anything gamer.mom would refuse is left out, not sent", GamerFarm.Core.SetShare.Sets(odd, now).Count == 0);
			Check("set sharing: at most 1000 sets go",
				GamerFarm.Core.SetShare.Sets(Enumerable.Range(1, 1200).Select(a => new GamerFarm.Core.SetFinder.SetRecord(1, (uint) a,
					[.. Enumerable.Range(1, 5).Select(i => new GamerFarm.Core.SetFinder.RecordCard($"{a}-C{i}", 3, 5, now))])).ToList(), now).Count == 1000);
			Check("set sharing: the same prices a minute later are no news - only a price changing is",
				(GamerFarm.Core.SetShare.Signature(GamerFarm.Core.SetShare.Sets(records, now)) == GamerFarm.Core.SetShare.Signature(GamerFarm.Core.SetShare.Sets(records, now.AddMinutes(1))))
				&& (GamerFarm.Core.SetShare.Signature(GamerFarm.Core.SetShare.Sets(records, now)) != GamerFarm.Core.SetShare.Signature(GamerFarm.Core.SetShare.Sets(
					[.. records.Select(r => r with { Cards = [.. r.Cards.Select(c => c with { UsdCents = c.UsdCents + 1 })] })], now))));

			// ── what comes back ──
			string table = """{"v":1,"at":"2026-10-19T06:00:00.000Z","s":[[900,[["A",3,20,600,2],["B",3,20,600,2],["C",3,20,600,1],["D",4,9,3600,1],["E",3,20,60,1]]],[901,[["A","3",20,600],["B",3,20,600],["C",3,20,600],["D",3,20,600],["E",3,20,600]]],[902,[["A",3,20,600]]],["x",[]]]}""";
			var parsed = GamerFarm.Core.SetShare.Parse(table, now);
			Check("set sharing: the shared list read back as records - '<app>-<name>', its price, listings, and when it was seen counted back from now; anything unreadable left out",
				(parsed.Count == 1) && (parsed[0].App == 900) && (parsed[0].Cards[0].Hash == "900-A") && (parsed[0].Cards[3].UsdCents == 4) && (parsed[0].Cards[3].Listings == 9)
				&& (parsed[0].Cards[3].SeenUtc == now.AddSeconds(-3600)), string.Join(",", parsed.Select(static p => p.App)));
			Check("set sharing: an answer that isn't the list is nothing, never an error",
				(GamerFarm.Core.SetShare.Parse("<html>", now).Count == 0) && (GamerFarm.Core.SetShare.Parse("""{"v":2,"s":[]}""", now).Count == 0) && (GamerFarm.Core.SetShare.Parse("[]", now).Count == 0));
			int before = finder.Known(now).Count;
			int taken = finder.Merge(parsed, now);
			Check("set sharing: what comes back, read by another copy within the hour, is known here - not read again - and never sent back as this copy's",
				(taken == 1) && (finder.Known(now).Count == before + 1) && !finder.ToFill(now).Contains(900u)
				&& finder.Records(now).Any(static r => r.App == 900) && !finder.Records(now, own: true).Any(static r => r.App == 900), string.Join(",", finder.ToFill(now)));

			// ── one go, against a pretend gamer.mom ──
			var site = new FakeSetsSite { Table = table };
			using var http = GamerFarm.Core.SetShare.MakeClient(site);
			var g = new GamerFarm.Config.GlobalConfig { CountMeAsUser = true, ShareCheapestSets = true };
			var off = new GamerFarm.Config.GlobalConfig { CountMeAsUser = true, ShareCheapestSets = false };
			var notCounted = new GamerFarm.Config.GlobalConfig { CountMeAsUser = false, ShareCheapestSets = true };
			Check("set sharing: on by default, and only while 'Count me as a user' is on",
				new GamerFarm.Config.GlobalConfig().ShareCheapestSets && GamerFarm.Core.SetShare.Sharing(g) && !GamerFarm.Core.SetShare.Sharing(off) && !GamerFarm.Core.SetShare.Sharing(notCounted));
			await GamerFarm.Core.SetShare.TickAsync(finder, http, off, true, now, CancellationToken.None);
			await GamerFarm.Core.SetShare.TickAsync(finder, http, notCounted, true, now, CancellationToken.None);
			await GamerFarm.Core.SetShare.TickAsync(finder, http, g, false, now, CancellationToken.None);
			Check("set sharing: off (or counting off, or the finder not looking) sends and fetches nothing at all", site.Calls.Count == 0);
			var go = await GamerFarm.Core.SetShare.TickAsync(finder, http, g, true, now, CancellationToken.None);
			Check("set sharing: on - its sets sent, then the shared list fetched and handed to the finder",
				go.Sent && (go.Got == 1) && (site.Calls.Count == 2) && (site.Calls[0].Method == "POST") && site.Calls[0].Body.Contains("\"s\":[[100,", StringComparison.Ordinal)
				&& (site.Calls[1].Method == "GET") && site.Calls.All(static c => c.Url == GamerFarm.Core.SetShare.Endpoint), string.Join(" | ", site.Calls.Select(static c => c.Method + " " + c.Url)));
			Check("set sharing: a plain gamer.farm User-Agent, JSON, and nothing about any account",
				site.Calls[0].UserAgent.StartsWith("gamer.farm/", StringComparison.Ordinal) && site.Calls[0].ContentType.StartsWith("application/json", StringComparison.Ordinal)
				&& !site.Calls[0].Body.Contains("steam", StringComparison.OrdinalIgnoreCase));
			await GamerFarm.Core.SetShare.TickAsync(finder, http, g, true, now.AddHours(1.5), CancellationToken.None);
			Check("set sharing: gentle - nothing again for 2 hours", site.Calls.Count == 2);
			await GamerFarm.Core.SetShare.TickAsync(finder, http, g, true, now.AddHours(2.1), CancellationToken.None);
			Check("set sharing: 2 hours on with nothing new, only the fetch - the same sets aren't sent again",
				(site.Calls.Count == 3) && (site.Calls[2].Method == "GET"));
			await GamerFarm.Core.SetShare.TickAsync(finder, http, g, true, now.AddHours(24.2), CancellationToken.None);
			Check("set sharing: a day on, the same sets go again so gamer.mom's copy of them doesn't age out",
				(site.Calls.Count == 5) && (site.Calls[3].Method == "POST"));
			site.Fail = true;
			int calls = site.Calls.Count;
			var down = await GamerFarm.Core.SetShare.TickAsync(finder, http, g, true, now.AddHours(31), CancellationToken.None);
			await GamerFarm.Core.SetShare.TickAsync(finder, http, g, true, now.AddHours(32), CancellationToken.None);
			Check("set sharing: gamer.mom not answering is nothing - no error, and it doesn't ask again for 2 hours",
				!down.Sent && (down.Taken == 0) && (site.Calls.Count == calls + 1), site.Calls.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));

			Check("set sharing: the setting - on, beside 'Share my farming totals', shown only while 'Count me as a user' is on, its words say what goes",
				GamerFarm.Config.Settings.Global.Single(static d => d.Name == "ShareCheapestSets") is { ShowWhen: "CountMeAsUser=true", Group: "Counting users", Label: "Share cheapest sets with other gamer.farm users" } d
				&& d.Tooltip.Contains("Nothing about you or your accounts", StringComparison.Ordinal) && d.Tooltip.Contains("priced again on the Steam market", StringComparison.Ordinal));
			Check("set sharing: the docs say what's shared and that it's only ever a candidate",
				Src("docs/cards-and-idling.md").Contains("Share cheapest sets with other gamer.farm users", StringComparison.Ordinal));
		} finally {
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);

			TestTemp.Gone(root);   // tried again while a late write lets go (slow Macs)
		}
	}
}

/// <summary>A pretend gamer.mom for the shared cheapest-sets list: notes each request, answers a send with "up" and a fetch with its table.</summary>
sealed class FakeSetsSite : HttpMessageHandler {
	public sealed record Call(string Method, string Url, string Body, string UserAgent, string ContentType);

	public List<Call> Calls { get; } = [];
	public string Table { get; set; } = """{"v":1,"at":null,"s":[]}""";
	public bool Fail { get; set; }

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
		Calls.Add(new Call(request.Method.Method, request.RequestUri?.ToString() ?? "", request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct),
			request.Headers.UserAgent.ToString(), request.Content?.Headers.ContentType?.ToString() ?? ""));

		if (Fail) {
			throw new HttpRequestException("no answer");
		}

		return new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
			Content = new StringContent(request.Method == HttpMethod.Post ? """{"up":true,"wait":21600}""" : Table)
		};
	}
}

/// <summary>
/// "Use gems for the most levels": each way winning in turn, the margin, keeping the gems when it isn't sure, never losing
/// money, the prices learned a few a look and read again before acting, and what it remembers. Fakes only.
/// </summary>
static class GemsChoiceChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-gems-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;

		try {
			const int Cad = 20;
			DateTime now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);
			GamerFarm.Core.MarketQuote Q(string hash, int lowest, int sales, double hoursOld = 0) => new(hash, Cad, lowest, lowest, sales, now.AddHours(-hoursOld).Ticks);
			string sack = GamerFarm.Core.SparePrices.SackHash;
			IReadOnlyList<long> costs = [24, 24, 24, 24, 30, 30];
			int sackPays = GamerFarm.Modules.GemsChoice.Receive(Q(sack, 50, 500), 0);

			// The levels money buys: the cheapest next levels first, the last in part, past the priced ones at the dearest.
			Check("gems: money into levels - the cheapest next levels first, the last one in part",
				(Math.Abs(GamerFarm.Modules.GemsChoice.LevelsFor(43, costs) - (1 + (19 / 24.0))) < 1e-9) && (GamerFarm.Modules.GemsChoice.LevelsFor(0, costs) == 0)
				&& (Math.Abs(GamerFarm.Modules.GemsChoice.LevelsFor(216, costs) - (6 + (60 / 37.5))) < 1e-9) && (GamerFarm.Modules.GemsChoice.LevelsFor(100, []) == 0));

			// A booster creator: Crypt (15 cards, 400 gems), Arcane Raise (5 cards, 1200 gems), and the closest badge's game.
			GamerFarm.Modules.Boosters.Page Page(uint tradable = 5000, uint untradable = 0) => new(tradable + untradable, tradable, untradable, new Dictionary<uint, GamerFarm.Modules.Boosters.Offer> {
				[500] = new(500, "Crypt", 1, 400, false, ""),
				[600] = new(600, "Arcane Raise", 1, 1200, false, ""),
				[700] = new(700, "Closest", 1, 1000, false, ""),
			});
			var ranking = new GamerFarm.Modules.BoosterPick.Ranking([new GamerFarm.Modules.BoosterPick.Candidate(700, "Closest", 1000, 6, 1, 3, 3, 0)], 0, 0, 0, 0);
			GamerFarm.Modules.GemsChoice.Inputs In(IReadOnlyList<long>? c, IReadOnlyCollection<uint>? never = null) => new(Cad, Page(), ranking, c, 0, never ?? [], now);
			FakeGemsMarket Market() {
				var m = new FakeGemsMarket();
				m.Live[sack] = Q(sack, 50, 500);
				return m;
			}
			var arcane = new GamerFarm.Modules.CardSet(600, "Arcane Raise", ["600-A", "600-B", "600-C", "600-D", "600-E"],
				new Dictionary<string, int> { ["600-A"] = 60, ["600-B"] = 60, ["600-C"] = 60, ["600-D"] = 60, ["600-E"] = 60 });

			// (a) a sack wins: nothing else priced, the closest badge is far behind.
			var ma = Market();
			var a = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), ma, 4, CancellationToken.None);
			Check("gems: (a) selling a sack wins when it buys the most levels",
				(a.Way == GamerFarm.Modules.GemsChoice.Way.Sack) && (a.Pick!.PerThousand == sackPays) && (Math.Abs(a.Pick.Levels - GamerFarm.Modules.GemsChoice.LevelsFor(sackPays, costs)) < 1e-9),
				GamerFarm.Modules.GemsChoice.Line(a));
			Check("gems: (d) the closest badge counted as automatic always did - 1,000 / the gems a level takes on average",
				a.Options.Single(static o => o.Way == GamerFarm.Modules.GemsChoice.Way.Badge).Levels is var lv && (Math.Abs(lv - (1000.0 / GamerFarm.Modules.BoosterPick.ExpectedGems(ranking.Ranked[0]))) < 1e-9));

			// (b) a Crypt pack sells sealed for more than its gems - and buys the most levels.
			var mb = Market();
			mb.Live["500-Crypt Booster Pack"] = Q("500-Crypt Booster Pack", 30, 20);
			var b = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), mb, 4, CancellationToken.None);
			Check("gems: (b) making a pack and selling it sealed wins when it pays more than its gems and buys clearly more",
				(b.Way == GamerFarm.Modules.GemsChoice.Way.PackSell) && (b.Pick!.App == 500), GamerFarm.Modules.GemsChoice.Line(b));

			// (c) Arcane Raise's cards sell for about 0.60 each: open the pack and sell them.
			var mc = Market();
			mc.Live["500-Crypt Booster Pack"] = Q("500-Crypt Booster Pack", 30, 20);
			mc.KnownSets[600] = arcane;
			var c = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), mc, 4, CancellationToken.None);
			Check("gems: (c) opening a pack and selling its 3 cards wins when the cards are worth the most - 3 x the set's average, after fees",
				(c.Way == GamerFarm.Modules.GemsChoice.Way.PackOpen) && (c.Pick!.App == 600) && (c.Pick.Proceeds == 3 * GamerFarm.Core.Seller.ReceiveFor(GamerFarm.Core.Seller.UndercutFor(60))),
				GamerFarm.Modules.GemsChoice.Line(c));
			var cNever = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs, [600u]), mc, 4, CancellationToken.None);
			Check("gems: never opens a game whose packs stay sealed ('Never open packs from these games')",
				cNever.Options.All(static o => !((o.Way == GamerFarm.Modules.GemsChoice.Way.PackOpen) && (o.App == 600))));

			// (d) the closest badge wins when money buys nothing (no level to buy), or levels are dear.
			var d1 = await GamerFarm.Modules.GemsChoice.WeighAsync(In([]), Market(), 4, CancellationToken.None);
			var d2 = await GamerFarm.Modules.GemsChoice.WeighAsync(In([500, 500]), Market(), 4, CancellationToken.None);
			Check("gems: (d) packs for the closest badge win when the money would buy no level, or too little",
				(d1.Way == GamerFarm.Modules.GemsChoice.Way.Badge) && (d2.Way == GamerFarm.Modules.GemsChoice.Way.Badge), GamerFarm.Modules.GemsChoice.Line(d2));

			// The margin: the owner's example - a sack 1.8 levels, an Arcane Raise pack 1.3, a Crypt pack sold 2.1: sell the pack.
			GamerFarm.Modules.GemsChoice.Option O(GamerFarm.Modules.GemsChoice.Way w, double levels, uint app = 0, string game = "") => new(w, app, game, 400, 0, 45, levels);
			var example = GamerFarm.Modules.GemsChoice.Decide([O(GamerFarm.Modules.GemsChoice.Way.Sack, 1.8), O(GamerFarm.Modules.GemsChoice.Way.PackOpen, 1.3, 600, "Arcane Raise"),
				O(GamerFarm.Modules.GemsChoice.Way.PackSell, 2.1, 500, "Crypt"), O(GamerFarm.Modules.GemsChoice.Way.Badge, 0.3, 700, "Closest")], true, costs, Cad);
			Check("gems: the owner's example - a sack 1.8 levels, Arcane Raise opened 1.3, Crypt sold sealed 2.1 → sell the Crypt pack",
				(example.Way == GamerFarm.Modules.GemsChoice.Way.PackSell) && GamerFarm.Modules.GemsChoice.Line(example).EndsWith("→ make a Crypt pack and sell it", StringComparison.Ordinal),
				GamerFarm.Modules.GemsChoice.Line(example));
			var close = GamerFarm.Modules.GemsChoice.Decide([O(GamerFarm.Modules.GemsChoice.Way.Sack, 1.8), O(GamerFarm.Modules.GemsChoice.Way.PackSell, 2.0, 500, "Crypt")], true, costs, Cad);
			var riskier = GamerFarm.Modules.GemsChoice.Decide([O(GamerFarm.Modules.GemsChoice.Way.Sack, 1.8), O(GamerFarm.Modules.GemsChoice.Way.PackSell, 2.1, 500, "Crypt"),
				O(GamerFarm.Modules.GemsChoice.Way.PackOpen, 2.2, 600, "Arcane Raise")], true, costs, Cad);
			var badgeClose = GamerFarm.Modules.GemsChoice.Decide([O(GamerFarm.Modules.GemsChoice.Way.Sack, 0.33), O(GamerFarm.Modules.GemsChoice.Way.Badge, 0.3, 700, "Closest")], true, costs, Cad);
			Check("gems: the margin - a riskier way only when it beats every safer one by 15% (2.0 against a sack's 1.8 isn't enough; 3 cards at 2.2 don't beat a pack at 2.1 by enough; a sack at 0.33 doesn't beat the badge's 0.3)",
				(close.Way == GamerFarm.Modules.GemsChoice.Way.Sack) && (riskier.Way == GamerFarm.Modules.GemsChoice.Way.PackSell) && (badgeClose.Way == GamerFarm.Modules.GemsChoice.Way.Badge)
				&& (GamerFarm.Modules.GemsChoice.MarginPct == 15));

			// Not sure: the gems stay loose.
			var noCosts = await GamerFarm.Modules.GemsChoice.WeighAsync(In(null), Market(), 4, CancellationToken.None);
			var noSack = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), new FakeGemsMarket(), 4, CancellationToken.None);
			var thinSack = new FakeGemsMarket();
			thinSack.Live[sack] = Q(sack, 50, 2);
			var thin = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), thinSack, 4, CancellationToken.None);
			var oldSack = new FakeGemsMarket();
			oldSack.Held[sack] = Q(sack, 50, 500, hoursOld: 30);
			var stale = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), oldSack, 4, CancellationToken.None);
			var nothing = GamerFarm.Modules.GemsChoice.Decide([], true, costs, Cad);
			Check("gems: not sure - what money buys unknown, no price for a sack (none, a thin market, or only an old one) - the gems stay loose",
				(noCosts.Way == GamerFarm.Modules.GemsChoice.Way.Keep) && (noSack.Way == GamerFarm.Modules.GemsChoice.Way.Keep) && (thin.Way == GamerFarm.Modules.GemsChoice.Way.Keep)
				&& (stale.Way == GamerFarm.Modules.GemsChoice.Way.Keep) && (nothing.Way == GamerFarm.Modules.GemsChoice.Way.Keep) && noSack.Why.Contains("sack", StringComparison.Ordinal),
				$"{noCosts.Way} {noSack.Way} {thin.Way} {stale.Way} {nothing.Way}");
			Check("gems: kept loose says so - '→ keep them loose (why)'",
				GamerFarm.Modules.GemsChoice.Line(noSack).Contains("→ keep them loose (no price for a sack", StringComparison.Ordinal), GamerFarm.Modules.GemsChoice.Line(noSack));

			// Never lose money: a pack that pays less than its gems would as a sack isn't a way at all, nor one that barely sells.
			var cheap = Market();
			cheap.Live["600-Arcane Raise Booster Pack"] = Q("600-Arcane Raise Booster Pack", 30, 50);   // 1,200 gems ≈ 0.52 as a sack; this pays 0.26
			cheap.Live["500-Crypt Booster Pack"] = Q("500-Crypt Booster Pack", 300, 1);                 // dear, but sold once in the last day
			var lose = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), cheap, 4, CancellationToken.None);
			Check("gems: never loses money - a pack that pays less than its gems as a sack, or one that hardly sells, is never a way",
				lose.Options.All(static o => o.Way != GamerFarm.Modules.GemsChoice.Way.PackSell) && (lose.Way == GamerFarm.Modules.GemsChoice.Way.Sack), GamerFarm.Modules.GemsChoice.Line(lose));
			var cheapCards = Market();
			cheapCards.KnownSets[600] = arcane with { Usd = arcane.Usd.ToDictionary(static k => k.Key, static _ => 5) };
			var loseCards = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), cheapCards, 4, CancellationToken.None);
			Check("gems: ...nor a pack whose 3 cards pay less than its gems", loseCards.Options.All(static o => o.Way != GamerFarm.Modules.GemsChoice.Way.PackOpen));

			// Gentle: prices it doesn't hold are learned a few a look, the cheapest packs first.
			var many = new FakeGemsMarket();
			many.Live[sack] = Q(sack, 50, 500);
			var big = new Dictionary<uint, GamerFarm.Modules.Boosters.Offer>();
			for (uint app = 1; app <= 12; app++) {
				big[app] = new(app, "G" + app, 1, 300 + app, false, "");
				many.Live[$"{app}-G{app} Booster Pack"] = new($"{app}-G{app} Booster Pack", Cad, null, null, 0, now.Ticks);   // nobody sells it
			}
			await GamerFarm.Modules.GemsChoice.WeighAsync(new(Cad, new(5000, 5000, 0, big), ranking, costs, 0, [], now), many, GamerFarm.Modules.GemsChoice.LearnALook, CancellationToken.None);
			Check("gems: gentle - prices it doesn't have are learned at most 4 a look (a sack's aside), the cheapest packs first",
				many.Asked.SequenceEqual([sack, "1-G1 Booster Pack", "set:1", "2-G2 Booster Pack", "set:2"]), string.Join(",", many.Asked));
			int asked = many.Asked.Count;
			await GamerFarm.Modules.GemsChoice.WeighAsync(new(Cad, new(5000, 5000, 0, big), ranking, costs, 0, [], now.AddMinutes(30)), many, GamerFarm.Modules.GemsChoice.LearnALook, CancellationToken.None);
			Check("gems: what it learned lately isn't asked again - the next look learns the next ones",
				many.Asked.Skip(asked).SequenceEqual(["3-G3 Booster Pack", "set:3", "4-G4 Booster Pack", "set:4"]), string.Join(",", many.Asked.Skip(asked)));

			// Right before acting: the price read again, and the choice made again with it.
			var moved = Market();
			moved.Live["500-Crypt Booster Pack"] = Q("500-Crypt Booster Pack", 30, 20);
			var was = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), moved, 4, CancellationToken.None);
			var still = await GamerFarm.Modules.GemsChoice.ConfirmAsync(was, In(costs), moved, CancellationToken.None);
			moved.Live["500-Crypt Booster Pack"] = Q("500-Crypt Booster Pack", 12, 20);
			var fell = await GamerFarm.Modules.GemsChoice.ConfirmAsync(was, In(costs), moved, CancellationToken.None);
			Check("gems: right before the gems are spent the pack is priced again - still the best, it goes; fallen, it waits for the next look",
				(was.Way == GamerFarm.Modules.GemsChoice.Way.PackSell) && (still.Way == GamerFarm.Modules.GemsChoice.Way.PackSell)
				&& (fell.Way == GamerFarm.Modules.GemsChoice.Way.Keep) && fell.Why.Contains("price moved", StringComparison.Ordinal), fell.Why);
			var cardsMoved = Market();
			cardsMoved.KnownSets[600] = arcane;
			var wasOpen = await GamerFarm.Modules.GemsChoice.WeighAsync(In(costs), cardsMoved, 4, CancellationToken.None);
			foreach (string h in arcane.Cards) {
				cardsMoved.Live[h] = Q(h, 60, 1);   // they hardly sell: each counts as nothing
			}
			var thinCards = await GamerFarm.Modules.GemsChoice.ConfirmAsync(wasOpen, In(costs), cardsMoved, CancellationToken.None);
			foreach (string h in arcane.Cards) {
				cardsMoved.Live[h] = Q(h, 60, 40);
			}
			var goodCards = await GamerFarm.Modules.GemsChoice.ConfirmAsync(wasOpen, In(costs), cardsMoved, CancellationToken.None);
			Check("gems: before a pack is opened to sell, every card is priced in the wallet's money - cards that hardly sell count as nothing",
				(wasOpen.Way == GamerFarm.Modules.GemsChoice.Way.PackOpen) && (thinCards.Way == GamerFarm.Modules.GemsChoice.Way.Keep) && (goodCards.Way == GamerFarm.Modules.GemsChoice.Way.PackOpen),
				$"{wasOpen.Way} {thinCards.Way} {goodCards.Way}");

			// The words.
			string line = GamerFarm.Modules.GemsChoice.Line(c);
			Check("gems: the preview line - '1,000 gems: open Closest packs for its badge = about 0.3 levels; sell a sack = 0.43 CAD = about 1.8 levels; ... → open an Arcane Raise pack and sell its cards'",
				line.StartsWith($"1,000 gems: open Closest packs for its badge = about 0.3 levels; sell a sack = {GamerFarm.Modules.BuyPlan.Money(sackPays, Cad)} = about 1.8 levels; ", StringComparison.Ordinal)
				&& line.Contains("make a Crypt pack and sell it = ", StringComparison.Ordinal)
				&& line.EndsWith("→ open an Arcane Raise pack and sell its cards", StringComparison.Ordinal), line);

			// Only while it's in play.
			var cfg = new GamerFarm.Config.BotConfig { BoosterMake = GamerFarm.Modules.BoosterPick.Auto };
			Check("gems: on by default, and only with buying cards on and 'Make booster packs' automatic",
				cfg.GemsForLevels && GamerFarm.Modules.GemsChoice.Applies(cfg, buying: true) && !GamerFarm.Modules.GemsChoice.Applies(cfg, buying: false)
				&& !GamerFarm.Modules.GemsChoice.Applies(new GamerFarm.Config.BotConfig { BoosterMake = GamerFarm.Modules.BoosterPick.Pick }, buying: true)
				&& !GamerFarm.Modules.GemsChoice.Applies(new GamerFarm.Config.BotConfig { BoosterMake = GamerFarm.Modules.BoosterPick.Auto, GemsForLevels = false }, buying: true));

			// What buying cards priced last: by account and money, a day at most; unknown and "can't buy by itself" told apart.
			var plan = new GamerFarm.Modules.BuyPlan { Currency = Cad };
			plan.Ranked.Add(new GamerFarm.Modules.BuyStep(1, "x", true, 0, 5, [new("1-a", 30)]));
			plan.Ranked.Add(new GamerFarm.Modules.BuyStep(2, "y", true, 0, 5, [new("2-a", 24)]));
			GamerFarm.Modules.GemsChoice.NoteCosts("gemsacct", plan, now);
			var noted = GamerFarm.Modules.GemsChoice.CostsOf("gemsacct", Cad, now.AddHours(2));
			var otherMoney = GamerFarm.Modules.GemsChoice.CostsOf("gemsacct", 1, now.AddHours(2));
			var tooOld = GamerFarm.Modules.GemsChoice.CostsOf("gemsacct", Cad, now.AddHours(25));
			plan.Block = GamerFarm.Modules.BuyBlock.Billing;
			GamerFarm.Modules.GemsChoice.NoteCosts("gemsacct", plan, now);
			var blocked = GamerFarm.Modules.GemsChoice.CostsOf("gemsacct", Cad, now);
			plan.Problem = "Steam didn't say what's in its wallet";
			GamerFarm.Modules.GemsChoice.NoteCosts("gemsacct", plan, now);
			var problem = GamerFarm.Modules.GemsChoice.CostsOf("gemsacct", Cad, now);
			GamerFarm.Modules.GemsChoice.ForgetCosts();
			Check("gems: the level costs from buying cards' last look - cheapest first, a day at most, in the wallet's money; billing details missing → money buys nothing; a problem → not known",
				(noted is [24, 30]) && (otherMoney == null) && (tooOld == null) && (blocked is { Count: 0 }) && (problem == null));

			// What it remembers: 10 listings a day, cards of opened packs for 3 days.
			var mem = GamerFarm.Modules.GemsChoice.Memory.Of("gemsmem");
			DateTime local = new(2026, 10, 19, 10, 0, 0, DateTimeKind.Local);
			int left0 = mem.LeftToday(local);
			mem.Listed(7);
			int left7 = mem.LeftToday(local);
			mem.Listed(5);
			int leftNone = mem.LeftToday(local);
			int leftTomorrow = mem.LeftToday(local.AddDays(1));
			mem.AddCards(600, ["A", "B", "C"], DateTime.UtcNow);
			mem.AddCards(601, ["Old"], DateTime.UtcNow.AddDays(-4));
			mem.Sacks = 2;
			mem.Save("gemsmem");
			GamerFarm.Modules.GemsChoice.Memory.ForgetLoaded();
			var back = GamerFarm.Modules.GemsChoice.Memory.Of("gemsmem");
			Check("gems: at most 10 listings a day; what's still to list kept over a restart, cards of opened packs let go of after 3 days",
				(left0 == 10) && (left7 == 3) && (leftNone == 0) && (leftTomorrow == 10) && (back.Sacks == 2) && (back.CardsNow().Count == 3) && back.CardsNow().All(static x => x.App == 600));

			// The packs it makes to sell: never opened by anything else, never counted as levelling a badge.
			var bm = new GamerFarm.Modules.BoosterPick.Memory();
			bm.Add(new(1, "Badge", 11, 0, DateTime.UtcNow));
			bm.Add(new(2, "Sealed", 22, 0, DateTime.UtcNow, For: GamerFarm.Modules.BoosterPick.ToSell));
			bm.Add(new(3, "Opened", 33, 0, DateTime.UtcNow, For: GamerFarm.Modules.BoosterPick.ToOpenAndSell));
			var busy = GamerFarm.Modules.BoosterPick.Busy(GamerFarm.Modules.BoosterPick.Auto, bm.Snapshot(), 0);
			Check("gems: a pack made to sell sealed is never opened (not 'to open'); packs made to sell are left out of 'Open booster packs' and 'Packs it doesn't open'; neither holds back buying that game",
				bm.Ids().SetEquals([11ul, 33ul]) && bm.ForSaleIds().SetEquals([22ul, 33ul]) && (bm.CountOwed() == 2) && busy.SequenceEqual([1u]));
			var oldJson = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Modules.BoosterPick.OwnPack>("""{"App":5,"Name":"x","Asset":9,"After":0,"At":"2026-10-19T00:00:00Z","Maybe":false,"SetSize":6}""");
			Check("gems: a pack saved by an older build reads as one for the badge", oldJson is { For: 0, App: 5 });
			var spareSays = GamerFarm.Core.Spare.PlanPacks([new GamerFarm.Core.SpareItem(33, 3, GamerFarm.Core.SpareKind.BoosterPack, "3-Opened Booster Pack", "Opened Booster Pack", true, true)],
				2, 0, [], static _ => null, new HashSet<ulong>([33ul]), static _ => null, 24, DateTime.UtcNow, own: bm.Ids());
			Check("gems: spare items' pack look leaves a pack made to sell alone (its cards are noted only when automatic opens it)",
				spareSays.Single() is { Open: false });
			Check("gems: spare items passes those packs as busy", Src("src/GamerFarm/Core/SpareRun.cs").Contains("HashSet<ulong> forSale = memory.ForSaleIds();", StringComparison.Ordinal));

			// The setting and the docs.
			Check("gems: the setting - 'Use gems for the most levels', on, under automatic booster packs, its words say the rules",
				GamerFarm.Config.Settings.Bot.Single(static s => s.Name == "GemsForLevels") is { Label: "Use gems for the most levels", ShowWhen: "BoosterMake=2", Group: "Making packs", Kind: GamerFarm.Config.SettingKind.Bool } gs
				&& gs.Tooltip.Contains("Buy missing cards", StringComparison.Ordinal) && gs.Tooltip.Contains("15%", StringComparison.Ordinal)
				&& gs.Tooltip.Contains("never sells for less than the gems are worth", StringComparison.OrdinalIgnoreCase) && gs.Tooltip.Contains("confirm each listing", StringComparison.Ordinal));
			string boostersGems = Src("src/GamerFarm/Modules/Boosters.Gems.cs");
			Check("gems: what it lists goes through the one listing path - inside the account's day, priced again right before, never under the gems' worth",
				boostersGems.Contains("Seller.SellAsync(Bot, offers, ct, mayAct: () => DayGate.Open", StringComparison.Ordinal)
				&& boostersGems.Contains("minReceive: Math.Max(minReceive, minSale)", StringComparison.Ordinal) && boostersGems.Contains("prefer: \"1\"", StringComparison.Ordinal));
			Check("gems: 'booster plan' and 'buy preview' show the choice and its numbers; the docs explain it",
				Src("src/GamerFarm/Commands.Booster.cs").Contains("Boosters.GemsPreviewAsync", StringComparison.Ordinal)
				&& Src("src/GamerFarm/CommandsBuy.cs").Contains("Boosters.GemsPreviewAsync", StringComparison.Ordinal)
				&& Src("docs/cards-and-idling.md").Contains("Use gems for the most levels", StringComparison.Ordinal));
		} finally {
			GamerFarm.Modules.GemsChoice.Memory.ForgetLoaded();
			GamerFarm.Modules.GemsChoice.ForgetCosts();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);

			TestTemp.Gone(root);   // tried again while a late write lets go (slow Macs)
		}
	}
}

/// <summary>A pretend market for the gems maths: prices held, what the market answers now (null: no answer), sets, and every ask noted.</summary>
sealed class FakeGemsMarket : GamerFarm.Modules.GemsChoice.IMarket {
	public Dictionary<string, GamerFarm.Core.MarketQuote> Held { get; } = [];
	public Dictionary<string, GamerFarm.Core.MarketQuote?> Live { get; } = [];
	public Dictionary<uint, GamerFarm.Modules.CardSet> Sets { get; } = [];
	public Dictionary<uint, GamerFarm.Modules.CardSet> KnownSets { get; } = [];
	public double? RateValue { get; set; } = 1;
	public List<string> Asked { get; } = [];

	public GamerFarm.Core.MarketQuote? Known(string hash, int currency) => Held.GetValueOrDefault(hash);

	public Task<GamerFarm.Core.MarketQuote?> QuoteAsync(string hash, int currency, CancellationToken ct) {
		Asked.Add(hash);

		if (Live.TryGetValue(hash, out GamerFarm.Core.MarketQuote? q) && (q != null)) {
			Held[hash] = q;

			return Task.FromResult<GamerFarm.Core.MarketQuote?>(q);
		}

		return Task.FromResult<GamerFarm.Core.MarketQuote?>(null);
	}

	public GamerFarm.Modules.CardSet? KnownSet(uint app) => KnownSets.GetValueOrDefault(app);

	/// <summary>A set asked before is answered from what was read (no ask), like the app's own set prices.</summary>
	public Task<(GamerFarm.Modules.CardSet? Set, bool Asked)> SetAsync(uint app, CancellationToken ct) {
		bool ask = !_read.Contains(app);

		if (ask) {
			_read.Add(app);
			Asked.Add("set:" + app);
		}

		return Task.FromResult((Sets.GetValueOrDefault(app), ask));
	}

	private readonly HashSet<uint> _read = [];

	public double? Rate(int currency) => RateValue;
}

/// <summary>The 1.8.2 settings clean-up: what the dashboard draws, the old keys still loading, the new defaults, the setup.</summary>
static class SettingsCleanupChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		var S = typeof(GamerFarm.Config.Settings);
		IReadOnlyList<GamerFarm.Config.SettingDef> bot = GamerFarm.Config.Settings.Bot, global = GamerFarm.Config.Settings.Global;
		GamerFarm.Config.SettingDef? B(string n) => bot.FirstOrDefault(d => d.Name == n);
		GamerFarm.Config.SettingDef? G(string n) => global.FirstOrDefault(d => d.Name == n);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-setclean-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config", "state"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Config.GlobalConfig wasGlobal = GamerFarm.Config.Live.Global;
		List<GamerFarm.Core.Bot> made = [];

		try {
			// ── hidden internals ──
			string[] hiddenBot = ["UIMode", "WarmUpMinMinutes", "WarmUpMaxMinutes", "BreakAwayAfterMinMinutes", "BreakAwayAfterMaxMinutes",
				"WakeDelayMinMinutes", "WakeDelayMaxMinutes", "QuietDelayMinMinutes", "QuietDelayMaxMinutes", "LegitStopMaxSeconds",
				"PureMainDayChancePct", "FarmingDelayMinutes", "SellPerRun", "SparePerRun", "SpareHumanPerLook", "SpareGapSeconds",
				"SpareHumanGapMinMinutes", "SpareHumanGapMaxMinutes", "SpareRunHours", "SparePriceMaxAgeHours", "SpareDumpPct",
				"SpareGemMarginPct", "BoosterCheckHours", "AchievementGrindGapMinMinutes", "AchievementGrindGapMaxMinutes", "SaleQuests",
				"SaleNextFest", "SaleGapMinSeconds", "SaleGapMaxSeconds", "SaleHumanGapMinMinutes", "SaleHumanGapMaxMinutes",
				"SaleCheckHours", "PointsCheckEveryHours", "BuyCheckHours", "ScamWatchMinMinutes", "ScamWatchMaxMinutes",
				"HealthMinHours", "HealthMaxHours"];
			string[] hiddenGlobal = ["WebRefreshSeconds", "OpenDashboardAfterAdd", "MarketGapSeconds", "PriceCacheHours",
				"UpdateCheckHours", "BackupJitterMinutes", "BackupRetryMinutes",
				"LoginStaggerSeconds", "ReconnectDelaySeconds", "ConnectionTimeoutSeconds", "LoginCooldownMinutes", "WebRequestGapMs",
				"TelegramLogColour", "DiscordLogColour", "TelegramChatId", "DiscordOwnerId"];
			List<string> notHidden = [.. hiddenBot.Where(n => B(n) is not { Hidden: true }), .. hiddenGlobal.Where(n => G(n) is not { Hidden: true })];
			Check("settings: the internals nobody tunes are hidden - 38 per account, 16 global (1.9.0: rep4rep's went to the add-on), \"Gems must beat selling by\" among them",
				notHidden.Count == 0 && (bot.Count(d => d.Hidden) >= 38) && (global.Count(d => d.Hidden) >= 16), string.Join(", ", notHidden));

			// Hidden is only the dashboard: the console finds it, sets it and lists it under 'config all'.
			var hcfg = new GamerFarm.Config.BotConfig();
			bool setsHidden = (GamerFarm.Config.Settings.FindBot("spareruNhours") is { } runHours) && (GamerFarm.Config.Settings.Apply(hcfg, runHours, "30") == null) && (hcfg.SpareRunHours == 30)
				&& (GamerFarm.Config.Settings.Find("UpdateCheckHours") != null);
			Check("settings: a hidden one still works from the console - found, set and explained", setsHidden);
			Check("settings: the dashboard never draws a hidden one, and doesn't count it with the advanced ones",
				Src("src/GamerFarm/wwwroot/app.js").Contains("(settingsTarget === GLOBAL ? schema.Global : schema.Bot).filter((d) => !d.Hidden)", StringComparison.Ordinal));

			var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
			var managed = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
				.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
			var robot = new GamerFarm.Core.Bot("clean1", new GamerFarm.Config.BotConfig { SteamLogin = "x" });
			made.Add(robot);
			managed["clean1"] = robot;
			string plain = await GamerFarm.Commands.RunAsync(mgr, "config clean1");
			string all = await GamerFarm.Commands.RunAsync(mgr, "config clean1 all");
			Check("settings: 'config <account>' leaves the hidden ones out, 'config <account> all' lists them",
				!plain.Contains("SpareRunHours", StringComparison.Ordinal) && all.Contains("SpareRunHours", StringComparison.Ordinal) && all.Contains("UIMode", StringComparison.Ordinal), plain.Length + "/" + all.Length);

			// Robot-only pacing is robot mode only - it did nothing on a human-mode account, where it showed.
			Check("settings: robot-only pacing settings are robot mode only",
				new[] { "SparePerRun", "SpareGapSeconds", "SaleGapMinSeconds", "SaleGapMaxSeconds" }.All(n => B(n)?.Mode == "rage"));

			Check("settings: the chat panels have a Disconnect",
				Src("src/GamerFarm/wwwroot/app.js").Contains("disconnectChat('TelegramChatId')", StringComparison.Ordinal)
				&& Src("src/GamerFarm/wwwroot/app.js").Contains("disconnectChat('DiscordOwnerId')", StringComparison.Ordinal));
			// ── ranges on one row ──
			List<string> pairProblems = [];

			foreach ((string lo, string hi) in GamerFarm.Config.Settings.RowPairs) {
				var a = B(lo) ?? G(lo);
				var z = B(hi) ?? G(hi);

				if ((a == null) || (z == null)) {
					pairProblems.Add($"{lo}/{hi} missing");
					continue;
				}

				if (string.IsNullOrWhiteSpace(a.Range) || (z.Range != null)) {
					pairProblems.Add($"{lo}: the row's label belongs on the first only");
				}

				if ((a.Section != z.Section) || (a.Group != z.Group) || (a.Advanced != z.Advanced) || (a.Hidden != z.Hidden) || (a.Mode != z.Mode)
					|| (a.ShowWhen != z.ShowWhen) || (a.Kind != z.Kind) || (GamerFarm.Config.Settings.UnitOf(a) != GamerFarm.Config.Settings.UnitOf(z))) {
					pairProblems.Add($"{lo}/{hi} don't match");
				}
			}

			Check("settings: every \"shortest / longest\" pair is one row - the row's label on the first, both halves alike",
				(pairProblems.Count == 0) && (GamerFarm.Config.Settings.RowPairs.Count >= 21)
				&& GamerFarm.Config.Settings.RowPairs.Contains(("FarmFromHour", "FarmUntilHour")) && GamerFarm.Config.Settings.RowPairs.Contains(("BreakMinMinutes", "BreakMaxMinutes")),
				string.Join("; ", pairProblems));
			Check("settings: a range of hours (from/until) is never put in order - it may run past midnight",
				!GamerFarm.Config.Settings.RangePairs.Any(p => p.Min.EndsWith("Hour", StringComparison.Ordinal)));

			// Every label reads on its own: in 'help', a search, "Only changed" and a message ("Longest break moved to 5").
			string[] orphans = [.. bot.Concat(global).Where(d => d.Label.StartsWith("...", StringComparison.Ordinal) || d.Label.StartsWith("And ", StringComparison.Ordinal)
				|| (d.Label is "Until" or "...to" or "...and") || d.Label.Contains("(minutes)", StringComparison.Ordinal) || d.Label.Contains("(hours)", StringComparison.Ordinal)
				|| d.Label.Contains("(days)", StringComparison.Ordinal) || d.Label.Contains("(seconds)", StringComparison.Ordinal)).Select(d => $"{d.Name} \"{d.Label}\"")];
			Check("settings: no label is a continuation of the one above (\"...up to\", \"And at most\") or says its unit in brackets", orphans.Length == 0, string.Join(", ", orphans));
			Check("settings: no two settings of one list share a label",
				bot.GroupBy(d => d.Label).All(g => g.Count() == 1) && global.GroupBy(d => d.Label).All(g => g.Count() == 1),
				string.Join(", ", bot.Concat(global).GroupBy(d => d.Label).Where(g => g.Count() > 1).Select(g => g.Key)));

			var fix = new GamerFarm.Config.BotConfig { BreakMinMinutes = 20, BreakMaxMinutes = 30 };
			GamerFarm.Config.Settings.Apply(fix, B("BreakMaxMinutes")!, "5");
			string moved = string.Join(" | ", GamerFarm.Config.Settings.FixRanges(fix, "BreakMaxMinutes").Select(s => s.ToEnglish()));
			Check("settings: a range put back in order says so in words that read alone", moved == "Shortest break moved to 5 to match", moved);

			// The unit after the box, worked out from the name; money and points say which.
			Check("settings: each number shows its unit - from the name, or said where the name can't",
				(GamerFarm.Config.Settings.UnitOf(B("BreakMinMinutes")!) == "minutes") && (GamerFarm.Config.Settings.UnitOf(B("BoostRestDaysMax")!) == "days")
				&& (GamerFarm.Config.Settings.UnitOf(B("DayOffChancePct")!) == "%") && (GamerFarm.Config.Settings.UnitOf(B("SpareMaxPrice")!) == "wallet currency")
				&& (GamerFarm.Config.Settings.UnitOf(B("PointsWeeklyCap")!) == "points") && (GamerFarm.Config.Settings.UnitOf(B("WeekdayHours")!) == null)
				&& (GamerFarm.Config.Settings.UnitOf(B("FarmFromHour")!) == null)
				&& bot.Concat(global).All(d => GamerFarm.Config.Settings.UnitOf(d) is not { } u || GamerFarm.Config.Settings.UnitWords.Contains(u)));
			Check("settings: money limits still say 0 spends nothing, right by the box",
				(B("PointsWeeklyCap")!.Zero == "spend nothing") && (B("BuyWeeklyLimit")!.Zero == "spend nothing") && (B("BuyDailyLimit")!.Zero == "spend nothing"));
			string help = await GamerFarm.Commands.RunAsync(mgr, "help BreakMinMinutes");
			Check("settings: 'help' gives the unit too", help.Contains("Between 1 and 180 minutes.", StringComparison.Ordinal) && help.Contains("Default: 2 minutes", StringComparison.Ordinal), help);
			string js = Src("src/GamerFarm/wwwroot/app.js");
			Check("settings: the page draws a pair as one row and a unit after the box, from what the schema sends",
				js.Contains("function pairHtml(lo, hi, values, defaults, depth)", StringComparison.Ordinal) && js.Contains("if (pairShortest(d) || chipRowOf(d, 'rest')) return false;", StringComparison.Ordinal)
				&& js.Contains("function unitHtml(def)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Web/WebHost.cs").Contains("Pairs = Settings.RowPairs.Select(", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Web/WebHost.cs").Contains("Units = Settings.Units(),", StringComparison.Ordinal)
				&& GamerFarm.Config.Settings.UnitWords.Where(u => u != "%").All(u => js.Contains($"case '{u}': return t('{u}');", StringComparison.Ordinal)));
			// ── merged settings: every old key still loads into the new one ──
			string cfgDir = Path.Combine(root, "config");
			GamerFarm.Config.GlobalConfig LoadG(string json) {
				File.WriteAllText(Path.Combine(cfgDir, "gamerFarm.json"), json);
				return GamerFarm.Config.ConfigStore.LoadGlobal();
			}

			GamerFarm.Config.BotConfig LoadB(string name, string json) {
				File.WriteAllText(Path.Combine(cfgDir, name + ".json"), json);
				return GamerFarm.Config.ConfigStore.LoadBot(name)!;
			}

			string OnDisk(string name) => File.ReadAllText(Path.Combine(cfgDir, name + ".json"));

			// Scam watch and account health: one chip each, and a pop-up kind each.
			var alerts = LoadG("""{ "ScamAlertTelegram": false, "ScamAlertDiscord": true, "ScamAlertPopup": false, "HealthAlertTelegram": true, "HealthAlertDiscord": true, "HealthAlertPopup": true }""");
			GamerFarm.Config.Live.Global = alerts;
			Check("migration: scam and health alerts - sent anywhere is the chip on, the pop-up switch is the pop-up kind",
				alerts.SendScamWarnings && !alerts.NotifyScam && alerts.SendHealthAlerts && alerts.NotifyHealth && (alerts.ScamAlertPopup == null) && (alerts.HealthAlertTelegram == null));
			Check("migration: a channel turned off on its own stays off for that channel until the chip is changed",
				!GamerFarm.Core.Notifier.OnChannel(GamerFarm.Topic.ScamWatch, "telegram") && GamerFarm.Core.Notifier.OnChannel(GamerFarm.Topic.ScamWatch, "discord")
				&& GamerFarm.Core.Notifier.OnChannel(GamerFarm.Topic.Health, "telegram") && OnDisk("gamerFarm").Contains("\"ScamAlertTelegram\": false", StringComparison.Ordinal)
				&& !OnDisk("gamerFarm").Contains("HealthAlertTelegram", StringComparison.Ordinal) && !OnDisk("gamerFarm").Contains("ScamAlertPopup", StringComparison.Ordinal));
			GamerFarm.Config.Settings.Apply(alerts, G("SendScamWarnings")!, "on");
			GamerFarm.Config.Settings.Follow(alerts, ["SendScamWarnings"]);
			Check("migration: ...and changing the chip puts that channel back with the others", GamerFarm.Core.Notifier.OnChannel(GamerFarm.Topic.ScamWatch, "telegram") && (alerts.ScamAlertTelegram == null));
			var bothOff = LoadG("""{ "ScamAlertTelegram": false, "ScamAlertDiscord": false, "HealthAlertDiscord": false }""");
			Check("migration: both channels off is the chip off; one is a channel off", !bothOff.SendScamWarnings && (bothOff.ScamAlertTelegram == null) && bothOff.SendHealthAlerts && (bothOff.HealthAlertDiscord == false));
			GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { SendScamWarnings = false };
			Check("settings: scam warnings and health alerts follow their chip, like every other kind of message",
				!GamerFarm.Core.Notifier.Wanted(GamerFarm.Topic.ScamWatch) && GamerFarm.Core.Notifier.Wanted(GamerFarm.Topic.Health)
				&& new GamerFarm.Config.GlobalConfig().SendScamWarnings && new GamerFarm.Config.GlobalConfig().NotifyScam && (G("ScamAlertTelegram") == null) && (G("HealthAlertPopup") == null)
				&& Src("src/GamerFarm/wwwroot/app.js").Contains("kinds.push(['SendScamWarnings', 'Scam warnings'], ['SendHealthAlerts', 'Health alerts']);", StringComparison.Ordinal));

			// Backup messages: one choice.
			Check("migration: \"Send backups\" and \"Tell me\" become one choice - off, only when one fails, after every backup",
				(LoadG("""{ "SendBackups": false, "BackupNotify": 1 }""").BackupMessages == 0) && (LoadG("""{ "SendBackups": true, "BackupNotify": 1 }""").BackupMessages == 2)
				&& (LoadG("""{ "SendBackups": true, "BackupNotify": 0 }""").BackupMessages == 1) && (LoadG("""{ "BackupNotify": 1 }""").BackupMessages == 2)
				&& (LoadG("{}").BackupMessages == 1) && !OnDisk("gamerFarm").Contains("SendBackups", StringComparison.Ordinal));
			GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { BackupMessages = 0 };
			Check("settings: backup messages off sends none", !GamerFarm.Core.Notifier.Wanted(GamerFarm.Topic.Backups));

			// The daily summary at one time of day.
			var daily = LoadG("""{ "DailyReportHour": 7, "DailyReportMinute": 45 }""");
			Check("migration: the daily summary's hour and minute become one time - 7 and 45 is 07:45",
				(daily.DailyReportTime == 465) && (daily.DailyReportHour == null) && !OnDisk("gamerFarm").Contains("DailyReportMinute", StringComparison.Ordinal)
				&& (LoadG("{}").DailyReportTime == 570) && (G("DailyReportTime")?.Kind == GamerFarm.Config.SettingKind.Time));
			var hourSet = new GamerFarm.Config.GlobalConfig();
			Check("settings: 'set DailyReportHour 8' still works - the time becomes 08:00",
				(GamerFarm.Config.Settings.FindGlobal("DailyReportHour") is { } dr) && (GamerFarm.Config.Settings.Apply(hourSet, dr, "8") == null) && (hourSet.DailyReportTime == 480));

			// Updates: "don't look for updates" is the fourth choice.
			var noLook = LoadG("""{ "CheckForUpdates": false, "UpdateMode": 1 }""");
			var looks = LoadG("""{ "CheckForUpdates": true, "UpdateMode": 2 }""");
			Check("migration: \"Notify if an update is available\" off is \"don't look for updates\"; on keeps the choice",
				(noLook.UpdateMode == GamerFarm.Core.UpdateModes.Off) && !noLook.LooksForUpdates && (looks.UpdateMode == GamerFarm.Core.UpdateModes.AtNight) && looks.LooksForUpdates
				&& !OnDisk("gamerFarm").Contains("CheckForUpdates", StringComparison.Ordinal) && (G("UpdateMode")!.Choices!.Contains("3 don't look for updates", StringComparison.Ordinal)));

			// Ban watch into account health.
			var bansOff = LoadB("bans1", """{ "SteamLogin": "x", "WatchBans": false }""");
			var bansOn = LoadB("bans2", """{ "SteamLogin": "x", "WatchBans": true }""");
			Check("migration: \"Watch for bans\" off turns account health's ban alert off; on leaves it on; the key goes",
				!bansOff.HealthAlertBans && bansOn.HealthAlertBans && (bansOff.WatchBans == null) && !OnDisk("bans1").Contains("WatchBans", StringComparison.Ordinal)
				&& GamerFarm.Modules.AccountHealth.Alerts(bansOn, "bans") && !GamerFarm.Modules.AccountHealth.Alerts(bansOff, "bans")
				&& (GamerFarm.Config.Settings.FindBot("WatchBans")?.Name == "HealthAlertBans"));

			// "Your other accounts": one list - and nothing that wasn't automatic becomes so.
			const string Id1 = "76561198000000001", Id2 = "76561198000000002";
			var masters = LoadB("own1", "{ \"SteamLogin\": \"x\", \"AcceptFromMasters\": true, \"TradeMasters\": \"" + Id1 + ", " + Id2 + "\" }");
			var notMasters = LoadB("own2", "{ \"SteamLogin\": \"x\", \"AcceptFromMasters\": false, \"TradeMasters\": \"" + Id1 + "\" }");
			var listed = LoadB("own3", "{ \"SteamLogin\": \"x\", \"AcceptFromMasters\": true, \"TradeMasters\": \"" + Id1 + "\", \"AutoTradeWith\": \"farm1:to\" }");
			Check("migration: \"Accept anything from your own accounts\" with them listed puts them in \"Your other accounts\", both ways - exactly as before",
				(masters.AutoTradeWith == Id1 + ", " + Id2) && (masters.TradeMasters == Id1 + ", " + Id2) && (masters.AcceptFromMasters == null) && !OnDisk("own1").Contains("AcceptFromMasters", StringComparison.Ordinal));
			Check("migration: ...off, nobody is added - an empty list stays nobody; a list already written wins",
				(notMasters.AutoTradeWith.Length == 0) && (listed.AutoTradeWith == "farm1:to"));

			var ownBot = new GamerFarm.Core.Bot("clean2", new GamerFarm.Config.BotConfig { SteamLogin = "y", TradeMasters = Id1 });
			made.Add(ownBot);
			var ownTrading = new GamerFarm.Modules.Trading(ownBot);
			bool nobody = ownTrading.Allowed().Count == 0;
			ownBot.Cfg.AutoTradeWith = Id2 + ":from";
			Dictionary<ulong, GamerFarm.Modules.Trading.Way> some = ownTrading.Allowed();
			Check("safety: a new account takes no items from anyone - \"Send items to\" never lets anybody take, and an empty list is nobody",
				nobody && (new GamerFarm.Config.BotConfig().AutoTradeWith.Length == 0) && (some.Count == 1) && (some[ulong.Parse(Id2)] == GamerFarm.Modules.Trading.Way.From)
				&& (B("AcceptFromMasters") == null) && (B("AutoTradeWith")?.Label == "Your other accounts") && (B("TradeMasters")?.Label == "Send items to") && B("TradeMasters")!.Advanced);

			// "Send items to" takes a name; the gem sacks and unopened packs go there when their own is empty.
			var sendMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
			var sendManaged = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
				.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(sendMgr)!;
			var mainBot = new GamerFarm.Core.Bot("mainacct", new GamerFarm.Config.BotConfig { SteamLogin = "m" });
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(mainBot, 76561198000000077UL);
			made.Add(mainBot);
			sendManaged["mainacct"] = mainBot;
			var sender = new GamerFarm.Config.BotConfig { TradeMasters = "mainacct" };
			var byId = new GamerFarm.Config.BotConfig { TradeMasters = "76561198000000077" };
			Check("settings: \"Send items to\" takes an account name or a SteamID64, and the sacks and packs follow it when their own is empty",
				(GamerFarm.Core.Looting.SendToId(sender, sendMgr) == 76561198000000077UL) && (GamerFarm.Core.Looting.SendToName(byId, "", "other", sendMgr) == "mainacct")
				&& (GamerFarm.Core.Looting.SendToName(byId, "  alt ", "", sendMgr) == "alt") && (GamerFarm.Core.Looting.SendToName(byId, "", "mainacct", sendMgr) == "")
				&& (GamerFarm.Core.Looting.SendToId(new GamerFarm.Config.BotConfig(), sendMgr) == 0));

			// Spare items: one keep-count, the largest.
			var keep = LoadB("keep1", """{ "SteamLogin": "x", "SpareKeepCopies": 1, "SpareKeepBackgrounds": 3, "SpareKeepEmoticons": 2 }""");
			Check("migration: the three keep-counts become one - the largest, the one that keeps the most",
				(keep.SpareKeepCopies == 3) && (keep.SpareKeepBackgrounds == null) && !OnDisk("keep1").Contains("SpareKeepEmoticons", StringComparison.Ordinal)
				&& (GamerFarm.Core.SpareRules.From(keep).KeepBackgrounds == 3) && (GamerFarm.Core.SpareRules.From(keep).KeepEmoticons == 3)
				&& (B("SpareKeepCopies")?.Label == "Keep this many of each item") && (B("SpareKeepBackgrounds") == null));
			Check("settings: what counts as spare is one row of chips - the five switches stay settings of their own",
				GamerFarm.Config.Settings.ChipRows["What counts as spare"].All(n => B(n) is { Kind: GamerFarm.Config.SettingKind.Bool })
				&& Src("src/GamerFarm/wwwroot/app.js").Contains("function chipRowHtml(first, defs, values, defaults, depth)", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Web/WebHost.cs").Contains("ChipRows = Settings.ChipRows,", StringComparison.Ordinal));
			Check("settings: a proxy is one row - its user name and password open under \"needs a sign-in\"",
				Src("src/GamerFarm/wwwroot/app.js").Contains("const PROXY_SIGNIN = { WebProxy: ['WebProxyUsername', 'WebProxyPassword'], AccountProxy: ['AccountProxyUsername', 'AccountProxyPassword'] };", StringComparison.Ordinal));

			// What follows a change - the dashboard and 'set' alike.
			var follow = new GamerFarm.Config.BotConfig { AutoReply = "afk", AutoReplyEnabled = true, CustomGameName = "x", CustomGameNameEnabled = true };
			GamerFarm.Config.Settings.Apply(follow, B("ClearNotifications")!, "off");
			GamerFarm.Config.Settings.Apply(follow, B("AutoReply")!, "");
			GamerFarm.Config.Settings.Apply(follow, B("CustomGameName")!, " ");
			GamerFarm.Config.Settings.Follow(follow, ["ClearNotifications", "AutoReply", "CustomGameName"]);
			Check("settings: one switch clears both of Steam's counters; an emptied reply or game name switches its switch off",
				!follow.ClearInventoryNotifications && !follow.AutoReplyEnabled && !follow.CustomGameNameEnabled && B("ClearInventoryNotifications")!.Hidden
				&& Src("src/GamerFarm/Web/WebHost.cs").Contains("Settings.Follow(body, [.. Settings.Bot.Where(", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Commands.cs").Contains("Settings.Follow(bot.Cfg, [def.Name]);", StringComparison.Ordinal));
			var keepOn = new GamerFarm.Config.BotConfig { AutoReply = "afk", AutoReplyEnabled = true };
			GamerFarm.Config.Settings.Follow(keepOn, ["AutoReplyOncePerDay"]);
			Check("settings: ...a reply with text in it is left alone", keepOn.AutoReplyEnabled);

			// Shown only while what they depend on is on.
			(string Name, string When)[] needs = [("CustomGameName", "CustomGameNameEnabled=true"), ("PlayWhileFarming", "CustomGameNameEnabled=true"),
				("AutoReply", "AutoReplyEnabled=true"), ("RotateEveryHours", "RotateIdleGames=true"), ("FarmHoursPerDay", "FarmInSittings=true"),
				("OfflineIdleGames", "OfflineIdleAtNight=true"), ("ResumeDelayMinutes", "PauseWhenYouPlay=true"), ("DonationsWhileAsleep", "AcceptDonations=true"),
				("IgnoreSuspiciousInvites", "AcceptFriendRequests=true"), ("FriendRequestDelayMinMinutes", "AcceptFriendRequests=true"),
				("AchievementBoost", "UnlockAchievements=true"),
				("AchievementMaxCompletionPct", "UnlockAchievements=true"), ("AchievementNeverGames", "UnlockAchievements=true"),
				("YieldToFamily", "IncludeFamilyLibrary=true"), ("BorrowFamilyCopy", "IncludeFamilyLibrary=true"), ("FamilyWaitMinutes", "IncludeFamilyLibrary=true"),
				("SendAroundHour", "SendEveryHours!=0")];
			(string Name, string When)[] needsGlobal = [("StuckAlarmHours", "StuckAlarm=true"), ("WeeklyReportDay", "WeeklyReport=true"), ("MiniOnTop", "Tray=true"),
				("NotifyEarnings", "TrayNotifications=true"), ("NotifyScam", "TrayNotifications=true")];
			string[] wrongWhen = [.. needs.Where(n => B(n.Name)?.ShowWhen != n.When).Select(n => n.Name)
				.Concat(needsGlobal.Where(n => G(n.Name) is { } d && (d.ShowWhen != n.When)).Select(n => n.Name))];
			Check("settings: what does nothing while its switch is off shows only once it's on", wrongWhen.Length == 0, string.Join(", ", wrongWhen));
			// Automatic pack making skips the never-open games, and the new-pack days decide which sealed packs are sent or sold.
			Check("settings: the never-open games and the new-pack days still show with opening off - they matter then too",
				(B("BoosterNeverOpen")?.ShowWhen == null) && (B("BoosterOpenNewDays")?.ShowWhen == null));
			Check("settings: Telegram's and Discord's commands show once there's a bot to take them",
				Src("src/GamerFarm/wwwroot/app.js").Contains("function chatCommandsShown(def)", StringComparison.Ordinal));

			// Plain words, the same words everywhere.
			string[] humanOnly = [.. bot.Where(d => (d.Mode == "legit") && d.Tooltip.StartsWith("Human mode only", StringComparison.Ordinal)).Select(d => d.Name)];
			Check("settings: \"human mode\" and \"robot mode\" - no \"Bot-like\", no \"Human mode only.\" on what only shows in human mode",
				(humanOnly.Length == 0) && !bot.Concat(global).Any(d => d.Tooltip.Contains("Bot-like", StringComparison.Ordinal))
				&& B("LegitMode")!.Tooltip.Contains("Robot-mode settings are hidden", StringComparison.Ordinal), string.Join(", ", humanOnly));
			(string Name, string Label)[] relabels = [("Enabled", "Run this account"), ("LegitMode", "Play like a person (human mode)"),
				("IUseThisAccount", "I also use this account in my own Steam app"), ("BlacklistedGames", "Never play these games"),
				("AchievementBoost", "Achievement hunt"), ("ShowInventoryValue", "Show inventory value"), ("CardSwaps", "Swap spare cards with other gamer.farm users"),
				("SpareKeepGems", "Gems never packed, sent or sold"),
				("BoosterKeepGems", "Gems packs never use"), ("LongerRhythms", "Quiet spells now and then"), ("ClearNotifications", "Clear Steam's notification counters")];
			(string Name, string Label)[] relabelsGlobal = [("MaxConcurrentFarming", "Accounts farming at once"), ("MarketCurrency", "Show inventory values in"),
				("WebSignInCode", "Ask for a Telegram code when signing in from outside"), ("DailyReportTime", "Daily summary at")];
			string[] notRelabelled = [.. relabels.Where(r => B(r.Name)?.Label != r.Label).Select(r => r.Name).Concat(relabelsGlobal.Where(r => G(r.Name)?.Label != r.Label).Select(r => r.Name))];
			Check("settings: the labels say what they do", notRelabelled.Length == 0, string.Join(", ", notRelabelled));
			Check("settings: money says it's the wallet's currency in plain words, and $5 is the equivalent of US$5",
				new[] { "SpareMaxPrice", "SpareDailyValue", "SpareMinSale" }.All(n => B(n)!.Tooltip.Contains("this account's Steam wallet currency", StringComparison.Ordinal) && !B(n)!.Tooltip.Contains("use the same value in your own currency", StringComparison.Ordinal))
				&& B("HoursUntilCardDrops")!.Tooltip.Contains("US$5", StringComparison.Ordinal) && B("HealthAlertLimited")!.Tooltip.Contains("US$5", StringComparison.Ordinal));
			// ── order: 12 sections per account, 9 global; money and items together at the end ──
			string[] botSections = [.. bot.Select(d => d.Section).Distinct()];
			string[] globalSections = [.. global.Select(d => d.Section).Distinct()];
			Check("settings: 12 sections per account, in order - everyday first, the money and items features together at the end, the log last",
				botSections.SequenceEqual(["Account", "Human mode", "What it plays", "Trading cards", "Free stuff", "Badges", "Achievements", "Safety", "Trades",
					"Friends & messages", "Items and spending", "Logging"]), string.Join(" | ", botSections));
			Check("settings: 7 global sections, in order (1.9.0: rep4rep's went with it to the add-on; 2.0.1: the Discord profile card is gone)",
				globalSections.SequenceEqual(["General", "Notifications", "Updates & plugins", "Backups", "All accounts", "Dashboard & phone",
					"Steam connection & logs"]), string.Join(" | ", globalSections));
			string[] items = [.. bot.Where(d => d.Section == "Items and spending").Select(d => d.Part ?? "").Distinct()];
			Check("settings: spare items, booster packs, Steam Points and buying cards are parts of one section at the end",
				items.SequenceEqual(["Spare items", "Booster packs", "Steam Points", "Buying cards"])
				&& new[] { "SpareItems", "BoosterMake", "OpenBoosterPacks", "SpendPoints", "BuyCards" }.All(n => B(n)!.Section == "Items and spending"), string.Join(", ", items));
			Check("settings: every part's settings come together, one run each",
				bot.Concat(global).Where(d => d.Part != null).GroupBy(d => (d.Section, d.Part)).All(g => {
					IReadOnlyList<GamerFarm.Config.SettingDef> list = bot.Contains(g.First()) ? bot : global;
					List<int> at = [.. g.Select(d => list.ToList().IndexOf(d))];
					return at.Max() - at.Min() == at.Count - 1;
				}));
			Check("settings: no setting is in two places - one name, one section, one list",
				(bot.Select(d => d.Name).Distinct().Count() == bot.Count) && (global.Select(d => d.Name).Distinct().Count() == global.Count)
				&& bot.Select(d => d.Name).Intersect(global.Select(d => d.Name)).SequenceEqual(["StatusEveryMinutes", "StatusQuietEveryMinutes"]));
			string[] noTip = [.. bot.Concat(global).Where(d => !d.Hidden && (d.Tooltip.Trim().Length < 20)).Select(d => d.Name)];
			Check("settings: every setting on the page has an explanation", noTip.Length == 0, string.Join(", ", noTip));
			Check("settings: the page draws parts under their own heading, each part's boxes in its own order",
				Src("src/GamerFarm/wwwroot/app.js").Contains("function partsHtml(section, fields, values, defaults)", StringComparison.Ordinal)
				&& GamerFarm.Config.Settings.GroupOrder.ContainsKey("Spare items") && GamerFarm.Config.Settings.GroupOrder.ContainsKey("Trades"));

			// ── the basic view: what a new account shows with "Show advanced" off ──
			var newRobot = new GamerFarm.Config.BotConfig();
			var newHuman = new GamerFarm.Config.BotConfig { LegitMode = true };
			GamerFarm.Config.Settings.ApplyLegitMode(newHuman, false);
			GamerFarm.Config.Settings.NewHumanAccount(newHuman);
			List<GamerFarm.Config.Settings.ViewRow> robotRows = GamerFarm.Config.Settings.BasicView(false, newRobot);
			List<GamerFarm.Config.Settings.ViewRow> humanRows = GamerFarm.Config.Settings.BasicView(false, newHuman);
			List<GamerFarm.Config.Settings.ViewRow> globalRows = GamerFarm.Config.Settings.BasicView(true, new GamerFarm.Config.GlobalConfig());
			string Names(List<GamerFarm.Config.Settings.ViewRow> r) => string.Join(", ", r.Select(x => x.Name));
			Check("settings: a new robot account shows 29 settings with Show advanced off (it was 46; 1.8.2: \"Level-up line shows\")", robotRows.Count == 29, $"{robotRows.Count}: {Names(robotRows)}");
			Check("settings: a new human-mode account shows about 33 (it was 55)", humanRows.Count is >= 31 and <= 35, $"{humanRows.Count}: {Names(humanRows)}");
			Check("settings: the global settings show 13 (it was 31; 1.9.0: Use rep4rep went to the add-on)", globalRows.Count == (OperatingSystem.IsWindows() ? 13 : 11), $"{globalRows.Count}: {Names(globalRows)}");
			Check("settings: ...in 11 sections on a new account (the log is all advanced), 5 global",
				(robotRows.Select(r => r.Section).Distinct().Count() == 11) && (globalRows.Select(r => r.Section).Distinct().Count() == 5),
				$"{robotRows.Select(r => r.Section).Distinct().Count()} / {globalRows.Select(r => r.Section).Distinct().Count()}");
			string[] mustShow = ["Enabled", "SteamLogin", "SteamPassword", "OnlineStatus", "IUseThisAccount", "LegitMode", "IdleGames", "IdleWholeLibrary", "RotateIdleGames",
				"SkipRefundableGames", "BlacklistedGames", "CustomGameNameEnabled", "FarmCards", "ClaimFree", "SaleEvents", "CraftBadges", "UnlockAchievements", "WatchForScams",
				"WatchHealth", "AcceptDonations", "CardSwaps", "AutoTradeWith", "AutoReplyEnabled", "SpareItems", "BoosterMake", "OpenBoosterPacks", "SpendPoints", "BuyCards"];
			Check("settings: ...and they are the ones that matter on day one", mustShow.All(n => robotRows.Any(r => r.Name == n)), string.Join(", ", mustShow.Where(n => !robotRows.Any(r => r.Name == n))));
			newRobot.SpendPoints = true;
			newRobot.BuyCards = true;
			Check("settings: once spending is on, its money limits show without Show advanced",
				new[] { "PointsKeepAtLeast", "PointsWeeklyCap", "BuyDailyLimit", "BuyWeeklyLimit" }.All(n => GamerFarm.Config.Settings.BasicView(false, newRobot).Any(r => r.Name == n)));

			// ── the defaults that changed - for new accounts only ──
			var fresh = new GamerFarm.Config.BotConfig();
			Check("defaults: a new account protects refunds, and starts with the auto-reply and the custom game name off",
				fresh.SkipRefundableGames && !fresh.AutoReplyEnabled && !fresh.CustomGameNameEnabled && fresh.JoinGroup);
			Check("defaults: a new human-mode account doesn't join the gamer.farm group; a robot one still does",
				!newHuman.JoinGroup && new GamerFarm.Config.BotConfig().JoinGroup
				&& Src("src/GamerFarm/Web/WebHost.cs").Contains("Settings.NewHumanAccount(cfg);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Commands.Copy.cs").Contains("Settings.NewHumanAccount(cfg);", StringComparison.Ordinal)
				&& Src("src/GamerFarm/Config/Import/IdlerImport.cs").Contains("Settings.NewHumanAccount(bot);", StringComparison.Ordinal));
			var oldFile = LoadB("old1", """{ "SteamLogin": "x", "AutoReply": "afk" }""");
			var chose = LoadB("old2", """{ "SteamLogin": "x", "SkipRefundableGames": false, "AutoReplyEnabled": false, "CustomGameNameEnabled": true }""");
			Check("defaults: an account from before keeps what it ran on - the old defaults where its file doesn't say",
				!oldFile.SkipRefundableGames && oldFile.AutoReplyEnabled && oldFile.CustomGameNameEnabled && OnDisk("old1").Contains("\"SkipRefundableGames\": false", StringComparison.Ordinal)
				&& !chose.SkipRefundableGames && !chose.AutoReplyEnabled && chose.CustomGameNameEnabled);
			GamerFarm.Config.ConfigStore.SaveBot("new1", new GamerFarm.Config.BotConfig { SteamLogin = "x" });
			var newOne = GamerFarm.Config.ConfigStore.LoadBot("new1")!;
			Check("defaults: ...and a new account's file keeps the new ones", newOne.SkipRefundableGames && !newOne.AutoReplyEnabled && !newOne.CustomGameNameEnabled);

			// Must not change: everything that spends, gives away or opens stays off, with its pop-up; scam watch stays on.
			Check("safety: spare items, Steam Points, buying cards, card swaps, Open in Steam, booster packs still off by default; money limits as they were",
				!fresh.SpareItems && !fresh.SpendPoints && !fresh.BuyCards && !fresh.CardSwaps && !fresh.SteamOpenButton && (fresh.BoosterMake == 0) && (fresh.OpenBoosterPacks == 0)
				&& !fresh.AcceptFairCardSwaps && !fresh.DeclineOtherTrades && (fresh.ClaimFree == 0) && (Math.Abs(fresh.BuyDailyLimit - 1.5f) < 0.001) && (Math.Abs(fresh.BuyWeeklyLimit - 8f) < 0.001)
				&& (fresh.PointsWeeklyCap == 3000) && (fresh.PointsKeepAtLeast == 1000) && (Math.Abs(fresh.SpareMaxPrice - 0.25f) < 0.001) && (fresh.SpareDailyItems == 10)
				&& (Math.Abs(fresh.SpareDailyValue - 1f) < 0.001) && (Math.Abs(fresh.SpareMinSale - 0.05f) < 0.001) && (Math.Abs(fresh.CardSwapMaxLoss - 0.03f) < 0.001) && (fresh.CardSwapsPerDay == 5)
				&& fresh.WatchForScams && fresh.ScamWatchStopTrades && fresh.ScamWatchCancelOffers && !fresh.ScamWatchRevokeKey && fresh.WatchHealth
				&& !new GamerFarm.Config.GlobalConfig().SteamOpenEveryAccount && !new GamerFarm.Config.GlobalConfig().WebRemoteAccess && (new GamerFarm.Config.GlobalConfig().WebRemoteOffAfter == 5)
				&& (new GamerFarm.Config.GlobalConfig().WebHost == "127.0.0.1") && !new GamerFarm.Config.GlobalConfig().PluginsEnabled && (fresh.CommandMasters.Length == 0));
			// ── the setup: fewest questions ──
			string app = Src("src/GamerFarm/wwwroot/app.js");
			int tutFrom = app.IndexOf("let tutorialStep = 0;", StringComparison.Ordinal), tutTo = app.IndexOf("async function closeTutorial()", StringComparison.Ordinal);
			string tut = (tutFrom >= 0) && (tutTo > tutFrom) ? app[tutFrom..tutTo] : "";
			Check("setup: a new install asks what kind of account, then the account - language only if nobody picked one, the rest only in the full tour",
				tut.Contains("return [askLanguage ? 'language' : null, hasAccounts ? 'welcome' : 'type',", StringComparison.Ordinal)
				&& tut.Contains("adv ? 'phone' : null, adv ? 'anywhere' : null, adv ? 'password' : null, adv ? 'notify' : null, adv ? 'updates' : null,", StringComparison.Ordinal)
				&& tut.Contains("const askLanguage = !(config && config.Global && config.Global.LanguagePicked);", StringComparison.Ordinal));
			Check("setup: one follow-up once it's signed in - a human-mode account's games, a robot's what to idle (always asked now)",
				tut.Contains("const steps = b.Legit ? (adv ? ['games', 'routine'] : ['games']) : ['idle'];", StringComparison.Ordinal)
				&& tut.Contains("changes.IdleWholeLibrary = s.idleKind === 'all';", StringComparison.Ordinal)
				&& tut.Contains("if (s.idleKind === 'all') { changes.RotateIdleGames = true; changes.SkipRefundableGames = true; }", StringComparison.Ordinal));
			Check("setup: the phone, messages and a daily backup are optional cards on the last screen, not more steps",
				tut.Contains("function tutOptionalCards()", StringComparison.Ordinal) && tut.Contains("goSetting('BackupAuto')", StringComparison.Ordinal) && tut.Contains("go('phone')", StringComparison.Ordinal));
			Check("setup: the card says \"My main account\" - the same question isn't asked twice; the nickname and the QR code are under More",
				!app.Contains("My main - I play on it", StringComparison.Ordinal) && tut.Contains("t('My main account')", StringComparison.Ordinal)
				&& tut.Contains("<details class=\"tut-more\"><summary>${esc(t('More'))}</summary>", StringComparison.Ordinal));
			Check("setup: the routine's numbers are the real defaults (13:00, 02:00, 5%), and a day off goes up to 60%, as the setting does",
				tut.Contains("DayStartTime: d.DayStartTime ?? 780", StringComparison.Ordinal) && tut.Contains("BedTime: d.BedTime ?? 120", StringComparison.Ordinal)
				&& tut.Contains("DayOffChancePct: d.DayOffChancePct ?? 5", StringComparison.Ordinal) && tut.Contains("${field('DayOffChancePct', 0, 60)}", StringComparison.Ordinal)
				&& (B("DayOffChancePct")!.Max == 60) && (new GamerFarm.Config.BotConfig().DayStartTime == 780) && (new GamerFarm.Config.BotConfig().BedTime == 120) && (new GamerFarm.Config.BotConfig().DayOffChancePct == 5));
			string[] neverInSetup = ["SpareItems", "SpendPoints", "BuyCards", "CardSwaps", "SteamOpenButton", "SteamOpenEveryAccount", "BoosterMake", "OpenBoosterPacks", "PointsOk"];
			Check("safety: the setup never turns on anything that sells, spends, swaps, opens packs or opens Steam",
				(tut.Length > 1000) && !neverInSetup.Any(n => tut.Contains(n, StringComparison.Ordinal)), string.Join(", ", neverInSetup.Where(n => tut.Contains(n, StringComparison.Ordinal))));

			// The welcome form asks the same as the walkthrough - and doesn't lose "I also use this account".
			string html = Src("src/GamerFarm/wwwroot/index.html");
			Check("setup: the welcome form asks what the walkthrough asks - nickname optional, the own-Steam-app question for a human-mode account",
				html.Contains("id=\"w-self-row\"", StringComparison.Ordinal) && html.IndexOf("w-type-human", StringComparison.Ordinal) < html.IndexOf("id=\"w-login\"", StringComparison.Ordinal)
				&& app.Contains("SelfSignIn: welcomeType === true && $('w-self').checked", StringComparison.Ordinal) && app.Contains("Name: typed || nameFromLogin(login)", StringComparison.Ordinal));

			// No double language question: the installer's pick counts.
			string setupRoot = Path.Combine(root, "setup");
			Directory.CreateDirectory(setupRoot);
			GamerFarm.Config.ConfigStore.UseRoot(setupRoot);
			Action<bool> wasStartWithWindows = GamerFarm.Config.SetupChoices.StartWithWindows;
			GamerFarm.Config.SetupChoices.StartWithWindows = static _ => { };
			int setupCode = GamerFarm.Config.SetupChoices.Apply(["Language=de"]);
			GamerFarm.Config.SetupChoices.StartWithWindows = wasStartWithWindows;
			bool pickedBySetup = GamerFarm.Config.ConfigStore.LoadGlobal().LanguagePicked;
			GamerFarm.Config.ConfigStore.UseRoot(root);
			var langCfg = new GamerFarm.Config.GlobalConfig();
			GamerFarm.Config.Settings.Apply(langCfg, G("Language")!, "fr");
			GamerFarm.Config.Settings.Follow(langCfg, ["Language"]);
			Check("setup: a language picked in the installer or changed here is picked - the walkthrough doesn't ask again",
				(setupCode == 0) && pickedBySetup && langCfg.LanguagePicked && !new GamerFarm.Config.GlobalConfig().LanguagePicked && (G("LanguagePicked") == null));
		} finally {
			foreach (GamerFarm.Core.Bot b in made) {
				await b.DisposeAsync();
			}

			GamerFarm.Config.Live.Global = wasGlobal;
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}
