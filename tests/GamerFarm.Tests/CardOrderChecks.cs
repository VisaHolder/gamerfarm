using System.Reflection;
using System.Text.Json;
using GamerFarm.Core;
using GamerFarm.Modules;

/// <summary>
/// 2.2.3: "Most valuable cards first" (farm order 6) from the app's own market prices, looked up gently; and the dashboard's
/// card list - each game's time left, playing now, and its Skip now, Never and Farm first buttons ('drops &lt;account&gt;
/// skip', 'set'). A pretend market only.
/// </summary>
static class CardOrderChecks {
	private const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;

	private static SparePrices.Game Shortlist(uint app, DateTime at, params (string Name, int Cents, SpareKind Kind)[] rows) =>
		new(app, 1, at.Ticks, rows.ToDictionary(r => $"{app}-{r.Name}", static r => new SparePrices.Row(r.Cents, r.Kind)));

	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-cardorder-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		GamerFarm.Config.GlobalConfig liveBefore = GamerFarm.Config.Live.Global;
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		SparePrices.Reset();
		CardValues.Reset();
		GamerFarm.Core.BotManager? mgr = null;

		try {
			DateTime now = DateTime.UtcNow;

			// ── what a game's cards are worth
			SparePrices.Keep(Shortlist(10, now, ("A", 40, SpareKind.Card), ("B", 20, SpareKind.Card), ("Foil", 900, SpareKind.FoilCard), ("Pack", 300, SpareKind.BoosterPack), ("Gone", 0, SpareKind.Card)));
			SparePrices.Keep(Shortlist(20, now.AddDays(-3), ("A", 5, SpareKind.Card), ("B", 5, SpareKind.Card)));
			SparePrices.Keep(Shortlist(30, now, ("A", 0, SpareKind.Card), ("Bg", 50, SpareKind.Background)));
			Check("card value: the average of its normal cards that sell - foils, packs and ones nobody sells left out", CardValues.CentsOf(10) == 30, $"{CardValues.CentsOf(10)}");
			Check("card value: a shortlist three days old is still used (kept a fortnight)", CardValues.CentsOf(20) == 5, $"{CardValues.CentsOf(20)}");
			Check("card value: no card on sale, or never priced - no price, never a guess", (CardValues.CentsOf(30) == null) && (CardValues.CentsOf(40) == null));

			// ── the order: priced first by value, the rest in the old order
			List<uint> ordered = [.. CardValues.Order(new uint[] { 40, 20, 30, 10, 50 }, static a => a)];
			Check("order: the most valuable cards first, then games with no known price in the order they came",
				ordered.SequenceEqual([10u, 20u, 40u, 30u, 50u]), string.Join(",", ordered));

			// ── looked up gently: at most once a day, fresh shortlists never, a round at a time
			List<uint> asked = [];
			CardValues.PriceGame = (app, _) => {
				lock (asked) {
					asked.Add(app);
				}

				SparePrices.Keep(Shortlist(app, DateTime.UtcNow, ("X", (int) app, SpareKind.Card)));

				return Task.FromResult(true);
			};
			Check("lookups: a shortlist under a day old isn't looked up again", !CardValues.Due(10, now) && CardValues.Due(20, now) && CardValues.Due(40, now));
			int round1 = await CardValues.LookUpAsync([10, 20, 40, .. Enumerable.Range(100, 20).Select(static i => (uint) i)], CancellationToken.None);
			Check("lookups: a round asks at most 10 games, and none that are fresh", (round1 == CardValues.MaxLookupsARound) && !asked.Contains(10u) && asked.Contains(20u) && asked.Contains(40u),
				$"{round1}: {string.Join(",", asked)}");
			Check("lookups: what came back is used straight away", CardValues.CentsOf(40) == 40, $"{CardValues.CentsOf(40)}");
			asked.Clear();
			CardValues.PriceGame = (app, _) => {
				lock (asked) {
					asked.Add(app);
				}

				return Task.FromResult(false);   // the market didn't answer
			};
			await CardValues.LookUpAsync([500], CancellationToken.None);
			await CardValues.LookUpAsync([500, 20, 40], CancellationToken.None);
			Check("lookups: a game the market didn't answer for isn't asked again the same day, nor one just priced", asked.SequenceEqual([500u]), string.Join(",", asked));
			Check("lookups: ...and again a day later", CardValues.Due(500, DateTime.UtcNow.AddDays(1).AddMinutes(1)));
			string src = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "CardValues.cs"));
			Check("lookups: through the price book's own queue, as background requests, never in the market's pause",
				src.Contains("PriceGame = SparePrices.PriceGameAsync", StringComparison.Ordinal) && src.Contains("PriceBook.Background.Value = true", StringComparison.Ordinal)
				&& src.Contains("PriceBook.PausedUntil != null", StringComparison.Ordinal));

			// ── the setting
			GamerFarm.Config.SettingDef order = GamerFarm.Config.Settings.FindBot("FarmingOrder")!;
			GamerFarm.Config.BotConfig set6 = new();
			Check("setting: \"Farm in this order\" has \"most valuable cards first\" as 6, and takes it",
				order.Choices!.Contains("6 most valuable cards first", StringComparison.Ordinal) && (GamerFarm.Config.Settings.Apply(set6, order, "6") == null) && (set6.FarmingOrder == 6));

			// ── the farmer's queue in that order, priority games still first, skipped games left out
			CardValues.PriceGame = static (_, _) => Task.FromResult(false);
			var bot = new Bot("harness-cardorder", new GamerFarm.Config.BotConfig { FarmingOrder = 6, PriorityGames = [50] });
			var farmer = new CardFarmer(bot);
			bot.AddModule(farmer);
			FarmTarget T(uint app, float hours, int cards = 3) => new() { AppId = app, GameName = $"Game {app}", HoursPlayed = hours, CardsRemaining = cards };
			List<FarmTarget> games = [T(30, 50), T(20, 1), T(10, 2), T(60, 90), T(50, 0)];
			List<uint> Order() => [.. ((IEnumerable<FarmTarget>) typeof(CardFarmer).GetMethod("Order", Inst)!.Invoke(farmer, [games])!).Select(static g => g.AppId)];
			List<uint> farmOrder = Order();
			Check("farm order 6: the priority game first, then by card value (30 cents, 20), then unpriced most played first (60 before 30)",
				farmOrder.SequenceEqual([50u, 10u, 20u, 60u, 30u]), string.Join(",", farmOrder));

			string farmerSrcEarly = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "CardFarmer.cs")).Replace("\r\n", "\n");
			var queue = (List<FarmTarget>) typeof(CardFarmer).GetField("_queue", Inst)!.GetValue(farmer)!;
			queue.AddRange(games);
			Check("skip: a game it farms can be left out", farmer.Skip(20) && !farmer.Skip(20) && farmer.Skipped.Contains(20u));
			Check("skip: ...and is gone from the order", !Order().Contains(20u) && (Order().Count == games.Count - 1), string.Join(",", Order()));
			Check("skip: put back, it's in the order again", farmer.Unskip(20) && !farmer.Unskip(20) && Order().Contains(20u));

			// A skip of the game farming now ends its farming at once - only that game's, even with another one on too.
			using CancellationTokenSource farmingNow = new();
			typeof(CardFarmer).GetField("_skipNow", Inst)!.SetValue(farmer, ((uint, CancellationTokenSource)?) (10u, farmingNow));
			typeof(Bot).GetProperty("PlayingApps")!.SetValue(bot, new List<uint> { 10, 60 });
			farmer.Skip(60);
			bool otherKept = !farmingNow.IsCancellationRequested;
			farmer.Skip(10);
			Check("skip: the game farming now stops at once - another game's skip leaves it farming, even with that game on too", otherKept && farmingNow.IsCancellationRequested);
			farmer.Unskip(10);
			farmer.Unskip(60);
			typeof(CardFarmer).GetField("_skipNow", Inst)!.SetValue(farmer, null);

			// Skipped games are out of the counts and the estimate.
			bot.CardsRemaining = 15;
			bot.GamesRemaining = 5;
			int estimateAll = farmer.EstimateMinutes;
			farmer.Skip(10);
			Check("skip: out of cards left, games left and the estimate at once", (bot.CardsRemaining == 12) && (bot.GamesRemaining == 4) && (farmer.EstimateMinutes < estimateAll)
				&& !farmer.Queue.Any(static g => g.AppId == 10) && farmer.SkippedGames.Any(static g => g.AppId == 10), $"{bot.CardsRemaining} {bot.GamesRemaining} {farmer.EstimateMinutes}/{estimateAll}");
			farmer.Unskip(10);
			Check("skip: put back, it counts again", (bot.CardsRemaining == 15) && farmer.Queue.Any(static g => g.AppId == 10) && (farmer.EstimateMinutes == estimateAll));

			// A badge look: skipped games come out before anything else reads it - the sitting's game included.
			farmer.Skip(20);
			List<FarmTarget> looked = farmer.LeaveOutSkipped([T(20, 1), T(10, 2)]);
			Check("badge look: a skipped game is left out, and kept apart for the card list", looked.Select(static g => g.AppId).SequenceEqual([10u])
				&& farmer.SkippedGames.Select(static g => g.AppId).SequenceEqual([20u]));
			Check("badge look: only skipped games left is not the end of the run - the skips stay", (farmer.LeaveOutSkipped([T(20, 1)]).Count == 0) && farmer.Skipped.Contains(20u));
			Check("badge look: nothing left at all ends the run - every skip is forgotten", (farmer.LeaveOutSkipped([]).Count == 0) && (farmer.Skipped.Count == 0));
			string cycle = farmerSrcEarly[farmerSrcEarly.IndexOf("private async Task<int> CycleAsync", StringComparison.Ordinal)..];
			Check("badge look: skipped games are out before the sitting's game is checked (so a skipped sitting game is treated as finished), and only-skipped isn't 'finished'",
				(cycle.IndexOf("found = LeaveOutSkipped(all);", StringComparison.Ordinal) is int leave and > 0) && (leave < cycle.IndexOf("sittingGameSetAside = true", StringComparison.Ordinal))
				&& (cycle.IndexOf("if ((found.Count == 0) && (all.Count > 0))", StringComparison.Ordinal) is int onlySkipped and > 0) && (onlySkipped < cycle.IndexOf("await FinishedSweepAsync", StringComparison.Ordinal)));

			queue.Add(games.Single(static g => g.AppId == 20));   // the next real look would have it back: the run ended

			// A playtime batch: a skipped game comes out and the rest carry on; none left ends it.
			List<FarmTarget> batch = [T(10, 0.5f), T(30, 0.2f)];
			bool endedA = farmer.SkippedFromBatch(batch, [10, 30]);
			farmer.Skip(10);
			bool endedB = farmer.SkippedFromBatch(batch, [10, 30]);
			farmer.Skip(30);
			bool endedC = farmer.SkippedFromBatch(batch, [10, 30]);
			Check("playtime batch: nothing skipped changes nothing; one skipped comes out and the rest carry on; the last one skipped ends it",
				!endedA && !endedB && endedC && (batch.Count == 0), $"{endedA} {endedB} {endedC} {batch.Count}");
			farmer.Unskip(10);
			farmer.Unskip(30);
			Check("playtime batch: its wait is woken by a skip of one of its games, and the loop looks at skips first",
				farmerSrcEarly.Contains("_bumpNow = ([.. batch.Select(static g => g.AppId)], wake);", StringComparison.Ordinal)
				&& farmerSrcEarly.Contains("await Bot.WaitForItemDropAsync(slice, wake.Token)", StringComparison.Ordinal)
				&& farmerSrcEarly.Contains("if (SkippedFromBatch(batch, started)) {", StringComparison.Ordinal));
			string farmerSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "CardFarmer.cs")).Replace("\r\n", "\n");
			Check("skip: the farming of that game takes the skip's token, and a skip is forgotten when the run ends",
				farmerSrc.Contains("}, skip.Token).ConfigureAwait(false);", StringComparison.Ordinal) && farmerSrc.Contains("_skipped.Clear();   // the run is over", StringComparison.Ordinal));

			// ── the command
			string skipSaid = GamerFarm.Commands.DropsSkip(bot, farmer, ["30"]);
			Check("drops skip: leaves the game out and says so", farmer.Skipped.Contains(30u) && skipSaid.Contains("left out of this farming run", StringComparison.Ordinal), skipSaid);
			Check("drops skip: bare lists what's left out", GamerFarm.Commands.DropsSkip(bot, farmer, []).Contains("(30)", StringComparison.Ordinal));
			Check("drops skip: twice says it's left out already", GamerFarm.Commands.DropsSkip(bot, farmer, ["30"]).Contains("already", StringComparison.Ordinal));
			Check("drops skip: a game with no cards left isn't skipped", GamerFarm.Commands.DropsSkip(bot, farmer, ["999"]).Contains("no cards left", StringComparison.Ordinal) && !farmer.Skipped.Contains(999u));
			Check("drops skip: not a number is said plainly", GamerFarm.Commands.DropsSkip(bot, farmer, ["abc"]).Contains("is not an appID", StringComparison.Ordinal));
			string offSaid = GamerFarm.Commands.DropsSkip(bot, farmer, ["30", "off"]);
			Check("drops skip off: puts it back", !farmer.Skipped.Contains(30u) && offSaid.Contains("back in", StringComparison.Ordinal), offSaid);
			Check("drops skip: in the command list, and allowed from farm.gamer.mom like 'drops'",
				GamerFarm.Commands.All.Single(static c => c.Name == "drops").Args.Contains("skip [appID] [off]", StringComparison.Ordinal)
				&& GamerFarm.Web.FarmWeb.CommandAllowed(null, "drops main skip 440") && GamerFarm.Web.FarmWeb.CommandAllowed(null, "drops main skip 440 off"));
			// One game onto a list, on the app's side - never a whole list from the page.
			bot.Cfg.BlacklistedGames = [730];
			bot.Cfg.PriorityGames = [];
			GamerFarm.Config.ConfigStore.SaveBot(bot.Name, bot.Cfg);
			await Task.WhenAll(Task.Run(() => GamerFarm.Commands.DropsList(bot, farmer, true, ["440"])), Task.Run(() => GamerFarm.Commands.DropsList(bot, farmer, true, ["570"])));
			Check("never: two quick adds both stay, and what was on the list stays", bot.Cfg.BlacklistedGames.Order().SequenceEqual([440u, 570u, 730u]), string.Join(",", bot.Cfg.BlacklistedGames));
			string again = GamerFarm.Commands.DropsList(bot, farmer, true, ["440"]);
			Check("never: a game already on it isn't added twice", (bot.Cfg.BlacklistedGames.Count(static a => a == 440) == 1) && again.Contains("already", StringComparison.Ordinal), again);
			GamerFarm.Commands.DropsList(bot, farmer, true, ["60"]);
			Check("never: also skips it now", farmer.Skipped.Contains(60u) && bot.Cfg.BlacklistedGames.Contains(60u));
			farmer.Unskip(60);
			GamerFarm.Commands.DropsList(bot, farmer, true, ["60", "off"]);
			Check("never off: takes just that one off", bot.Cfg.BlacklistedGames.Order().SequenceEqual([440u, 570u, 730u]));
			await Task.WhenAll(Task.Run(() => GamerFarm.Commands.DropsList(bot, farmer, false, ["50"])), Task.Run(() => GamerFarm.Commands.DropsList(bot, farmer, false, ["20"])));
			GamerFarm.Commands.DropsList(bot, farmer, false, ["50"]);
			Check("farm first: two quick adds both stay, none twice", bot.Cfg.PriorityGames.Order().SequenceEqual([20u, 50u]), string.Join(",", bot.Cfg.PriorityGames));
			Check("never and first: saved to the account's file", File.ReadAllText(Path.Combine(root, "config", "harness-cardorder.json")).Contains("570", StringComparison.Ordinal));
			Check("never and first: not an appID is said plainly", GamerFarm.Commands.DropsList(bot, farmer, false, ["x"]).Contains("is not an appID", StringComparison.Ordinal));
			bot.Cfg.PriorityGames = [50];
			Check("never and farm first: both lists can be changed from farm.gamer.mom",
				GamerFarm.Web.FarmWeb.CommandAllowed(null, "drops main never 440") && GamerFarm.Web.FarmWeb.CommandAllowed(null, "drops main first 440 off")
				&& GamerFarm.Web.FarmWeb.SettingAllowed(GamerFarm.Config.Settings.FindBot("BlacklistedGames")!, null, "440,730")
				&& GamerFarm.Web.FarmWeb.SettingAllowed(GamerFarm.Config.Settings.FindBot("PriorityGames")!, null, "440,730"));

			// ── the dashboard's card list
			farmer.Skip(30);
			bot.Cfg.BlacklistedGames = [60];
			bot.Cfg.HoursUntilCardDrops = 2;
			using JsonDocument answer = JsonDocument.Parse(JsonSerializer.Serialize(GamerFarm.Web.WebHost.CardsAnswer(bot, farmer)));
			JsonElement Row(uint app) => answer.RootElement.GetProperty("Games").EnumerateArray().Single(g => g.GetProperty("AppId").GetUInt32() == app);
			int expect20 = farmer.EstimateMinutesFor(games.Single(static g => g.AppId == 20));
			Check("card list: each game's time left is the 'cards' estimate for that game (its cards, and the playtime still to build)",
				(Row(20).GetProperty("Minutes").GetInt32() == expect20) && (expect20 == farmer.MinutesForDrops(20, 3) + 60)
				&& (Row(10).GetProperty("Minutes").GetInt32() == farmer.MinutesForDrops(10, 3)), $"{Row(20).GetProperty("Minutes")} vs {expect20}");
			Check("card list: the one playing now is marked, the others aren't", Row(10).GetProperty("Playing").GetBoolean() && !Row(20).GetProperty("Playing").GetBoolean());
			Check("card list: skipped, never and farm first are each said - what the buttons go by",
				Row(30).GetProperty("Skipped").GetBoolean() && !Row(20).GetProperty("Skipped").GetBoolean() && Row(60).GetProperty("Never").GetBoolean()
				&& Row(50).GetProperty("First").GetBoolean() && !Row(10).GetProperty("First").GetBoolean());
			Check("card list: the rest is as before - cards, hours, name", (Row(20).GetProperty("Cards").GetInt32() == 3) && (Row(20).GetProperty("Hours").GetDouble() == 1)
				&& (Row(20).GetProperty("Name").GetString() == "Game 20"));
			string appJs = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "wwwroot", "app.js"));
			string buttons = appJs[appJs.IndexOf("async function cardGameButton", StringComparison.Ordinal)..];
			buttons = buttons[..buttons.IndexOf("\n}", StringComparison.Ordinal)];
			Check("card list: its buttons send one game each - 'drops <account> skip|never|first' - through the dashboard's own command call, never a list",
				buttons.Contains("`drops ${name} ${what} ${app}`", StringComparison.Ordinal) && buttons.Contains("const run = (line) => post('/api/command', { Line: line })", StringComparison.Ordinal)
				&& !buttons.Contains("set ${name}", StringComparison.Ordinal) && !buttons.Contains("loadConfig", StringComparison.Ordinal));

			// ── the buttons' commands, end to end on an account
			mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false, FileLogging = false });
			Bot? added = await mgr.AddAsync("harness-cardbtn", new GamerFarm.Config.BotConfig { Enabled = false, BlacklistedGames = [730] });
			Check("buttons: the account is there", added != null);

			if (added != null) {
				if (BotManager.ModuleOf<CardFarmer>(added) is not { } addedFarmer) {
					addedFarmer = new CardFarmer(added);
					added.AddModule(addedFarmer);
				}

				((List<FarmTarget>) typeof(CardFarmer).GetField("_queue", Inst)!.GetValue(addedFarmer)!).Add(T(440, 5));
				string never = await GamerFarm.Commands.RunAtThisPcAsync(mgr, "drops harness-cardbtn never 440");
				string first = await GamerFarm.Commands.RunAtThisPcAsync(mgr, "drops harness-cardbtn first 440");
				string skip = await GamerFarm.Commands.RunAtThisPcAsync(mgr, "drops harness-cardbtn skip 440");
				Check("buttons: Never adds to the list as it was (and skips it), Farm first to its list",
					added.Cfg.BlacklistedGames.SequenceEqual([730u, 440u]) && added.Cfg.PriorityGames.SequenceEqual([440u]) && addedFarmer.Skipped.Contains(440u),
					$"{never} | {first} | {skip}");
			}
		} finally {
			if (mgr != null) {
				await mgr.RemoveAsync("harness-cardbtn");
			}

			SparePrices.Reset();
			CardValues.Reset();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.Live.Global = liveBefore;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			TestTemp.Gone(root);
		}
	}
}
