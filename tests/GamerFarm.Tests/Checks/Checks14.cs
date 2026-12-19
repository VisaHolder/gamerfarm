using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── 1.8.0: the dashboard's restore of a locked backup - held, its password, then the usual Restore ─────────────
internal static void Block219() {
	string src = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHost.cs")).Replace("\r\n", "\n");
	string mine = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Web", "WebHostBackups.cs")).Replace("\r\n", "\n");
	int check = src.IndexOf("app.MapPost(\"/api/restore/check\"", StringComparison.Ordinal);
	Check("dashboard: a locked backup is held for its password before anything is inspected or written",
		check > 0 && src.IndexOf("if (LockedBackup.IsLocked(bytes)) {", check, StringComparison.Ordinal) is > 0 and int at
		&& at < src.IndexOf("Backup.Inspection check = Backup.Inspect(bytes);", check, StringComparison.Ordinal));
	int unlock = mine.IndexOf("app.MapPost(\"/api/restore/unlock\"", StringComparison.Ordinal);
	Check("dashboard: opening one is for this PC and home only, signed in, like every restore",
		unlock > 0 && mine.IndexOf("if (!Authorised(ctx)) {", unlock, StringComparison.Ordinal) > 0 && mine.IndexOf("if (FromOutside(ctx)) {", unlock, StringComparison.Ordinal) > 0);
	Check("dashboard: the password is never logged", !System.Text.RegularExpressions.Regex.IsMatch(mine, @"Log\.\w+\([^;]*[Pp]assword[^;]*;"));
	Check("dashboard: a wrong password may be typed again, a few times only",
		mine.Contains("_locked = again && (l.Wrong + 1 < WrongPasswordsAllowed) ? l with { Wrong = l.Wrong + 1 } : null;", StringComparison.Ordinal));
}

// ── 1.8.0 spare items: what's spare, what's never touched, gems vs sell, caps, the first-run ok ────────────────
internal static async Task Block220Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-spare-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
	GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);
	bool wasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	var heard = new List<(GamerFarm.Topic Topic, string Source, string Text)>();
	Action<GamerFarm.Topic, string, string> onHeard = (topic, src, text) => { lock (heard) { heard.Add((topic, src, text)); } };
	GamerFarm.Log.Published += onHeard;

	try {
		DateTime now = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
		DateTime old = now.AddDays(-30);
		const uint G = 999990;   // a made-up game

		GamerFarm.Core.SpareItem SCard(ulong id, string name = "Scout", uint game = G, bool foil = false, bool tradable = true, int gooType = 2) =>
			new(id, game, foil ? GamerFarm.Core.SpareKind.FoilCard : GamerFarm.Core.SpareKind.Card, $"{game}-{name}{(foil ? " (Foil)" : "")}", name, tradable, true, 1, gooType, foil ? 1 : 0);

		// Everything priced at 10 cents a minute ago, a sack of gems at 300, 40 gems an item, all came in a month ago.
		GamerFarm.Core.SparePlan Plan(List<GamerFarm.Core.SpareItem> items, GamerFarm.Core.SpareRules rules, Dictionary<uint, int>? levels = null,
			Dictionary<uint, int>? foilLevels = null, Func<GamerFarm.Core.SpareItem, GamerFarm.Core.MarketPrice?>? price = null,
			Func<ulong, DateTime?>? received = null, HashSet<ulong>? busy = null, int? sack = 300, Func<GamerFarm.Core.SpareItem, int?>? gems = null) =>
			GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
				Items = items,
				Badges = new GamerFarm.Core.SpareBadges(levels ?? new Dictionary<uint, int> { [G] = 5 }, foilLevels ?? []),
				Rules = rules,
				Received = received ?? (_ => old),
				Busy = busy ?? [],
				Price = price ?? (_ => new GamerFarm.Core.MarketPrice(10, now.AddMinutes(-1), 10, 20)),
				Sack = sack is int s ? new GamerFarm.Core.MarketPrice(s, now.AddMinutes(-1)) : null,
				GemValue = gems ?? (_ => 40),
				Now = now
			});

		GamerFarm.Core.SpareVerdict VerdictOf(GamerFarm.Core.SparePlan p, ulong id) => p.Decisions.Single(d => d.Item.AssetId == id).Verdict;
		string WhyOf(GamerFarm.Core.SparePlan p, ulong id) => p.Decisions.Single(d => d.Item.AssetId == id).Why.ToEnglish();
		var rules = new GamerFarm.Core.SpareRules { On = true };
		bool Acted(GamerFarm.Core.SpareVerdict v) => v is GamerFarm.Core.SpareVerdict.Gems or GamerFarm.Core.SpareVerdict.Sell;

		// ── what counts as spare
		var maxed = Plan([SCard(1), SCard(2), SCard(3)], rules);
		Check("spare: a finished badge's cards are spare, all but the copy kept", maxed.Actions.Count == 2 && !Acted(VerdictOf(maxed, 3)),
			string.Join(",", maxed.Decisions.Select(static d => $"{d.Item.AssetId}:{d.Verdict}")));
		var level2 = Plan([SCard(1), SCard(2), SCard(3), SCard(4)], rules, new Dictionary<uint, int> { [G] = 2 });
		Check("spare: at badge level 2 it keeps 3 of each card, the 4th is spare", level2.Actions.Count == 1, string.Join(",", level2.Decisions.Select(static d => d.Verdict)));
		var needed = Plan([SCard(1), SCard(2), SCard(3)], rules, new Dictionary<uint, int> { [G] = 2 });
		Check("spare: never touches a card the badge still needs", needed.Actions.Count == 0 && needed.Decisions.All(static d => d.Verdict == GamerFarm.Core.SpareVerdict.NotSpare));
		var noBadge = Plan([SCard(1), SCard(2), SCard(3), SCard(4), SCard(5)], rules, new Dictionary<uint, int>());
		Check("spare: with no badge yet, 5 copies are all needed", noBadge.Actions.Count == 0);
		var others = Plan([
			new(50, G, GamerFarm.Core.SpareKind.BoosterPack, $"{G}-Pack", "Pack", true, true),
			new(51, 753, GamerFarm.Core.SpareKind.Gems, "753-Gems", "Gems", true, false, 5000),
			new(52, 753, GamerFarm.Core.SpareKind.GemSack, "753-Sack of Gems", "Sack of Gems", true, true, 3),
			new(53, 753, GamerFarm.Core.SpareKind.Other, "753-Sticker", "Sticker", true, true),
			new(54, 753, GamerFarm.Core.SpareKind.Other, "753-Sticker", "Sticker", true, true)], rules);
		Check("spare: packs, gems, sacks and other items are never spare items", others.Decisions.Count == 0);
		var bgs = Plan([new(60, G, GamerFarm.Core.SpareKind.Background, $"{G}-Sky", "Sky", true, true, 1, 3, 0), new(61, G, GamerFarm.Core.SpareKind.Background, $"{G}-Sky", "Sky", true, true, 1, 3, 0),
			new(62, G, GamerFarm.Core.SpareKind.Emoticon, $"{G}-:x:", ":x:", true, true, 1, 4, 0), new(63, G, GamerFarm.Core.SpareKind.Emoticon, $"{G}-:x:", ":x:", true, true, 1, 4, 0)], rules);
		Check("spare: a duplicate background and emoticon - one of each kept", bgs.Actions.Count == 2 && bgs.Actions.Select(static d => d.Item.Name).Order().SequenceEqual([":x:", "Sky"]));
		var bgsOff = Plan([new(60, G, GamerFarm.Core.SpareKind.Background, $"{G}-Sky", "Sky", true, true), new(61, G, GamerFarm.Core.SpareKind.Background, $"{G}-Sky", "Sky", true, true)],
			new GamerFarm.Core.SpareRules { On = true, Backgrounds = false });
		Check("spare: duplicate backgrounds switched off - none spare", bgsOff.Actions.Count == 0);
		var keepTwo = Plan([SCard(1), SCard(2), SCard(3)], new GamerFarm.Core.SpareRules { On = true, KeepCopies = 2 });
		Check("spare: 'keep this many' 2 - only the third copy is spare", keepTwo.Actions.Count == 1);

		// ── never spare, each rule on its own
		var last = Plan([SCard(1)], rules);
		Check("keep: with the default (keep 1) the last copy stays", last.Actions.Count == 0 && VerdictOf(last, 1) == GamerFarm.Core.SpareVerdict.NotSpare);
		Check("keep: 'keep 0' can be set - it means keep none, of every kind", GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareKeepCopies = 0 }) is { KeepCopies: 0, KeepBackgrounds: 0, KeepEmoticons: 0 }
			&& GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()) is { KeepCopies: 1, KeepBackgrounds: 1, KeepEmoticons: 1 });
		var lastZero = Plan([SCard(1), new(60, G, GamerFarm.Core.SpareKind.Background, $"{G}-Sky", "Sky", true, true, 1, 3, 0)],
			new GamerFarm.Core.SpareRules { On = true, KeepCopies = 0, KeepBackgrounds = 0 });
		Check("keep: at 0 the last copy of a finished badge's card and of a background can go", lastZero.Actions.Count == 2, string.Join(",", lastZero.Decisions.Select(static d => d.Verdict)));
		var neededZero = Plan([SCard(1), SCard(2)], new GamerFarm.Core.SpareRules { On = true, KeepCopies = 0 }, new Dictionary<uint, int> { [G] = 3 });
		var foilZero = Plan([SCard(1, foil: true)], new GamerFarm.Core.SpareRules { On = true, KeepCopies = 0, Foils = true }, foilLevels: []);
		Check("keep: at 0, cards a badge still needs are never spared (plain and foil)", neededZero.Actions.Count == 0 && foilZero.Actions.Count == 0
			&& neededZero.Decisions.All(static d => d.Verdict == GamerFarm.Core.SpareVerdict.NotSpare));
		var lastBusy = Plan([SCard(1), SCard(2)], rules, busy: [2]);
		Check("never: a copy in a trade offer isn't counted as the one kept - the other stays as the last copy",
			VerdictOf(lastBusy, 2) == GamerFarm.Core.SpareVerdict.Protected && VerdictOf(lastBusy, 1) == GamerFarm.Core.SpareVerdict.NotSpare && lastBusy.Actions.Count == 0);
		var listed = Plan([SCard(1), SCard(2), SCard(3)], rules, busy: [1]);
		Check("never: anything on the market or in an offer is untouched", VerdictOf(listed, 1) == GamerFarm.Core.SpareVerdict.Protected
			&& WhyOf(listed, 1).Contains("trade offer", StringComparison.Ordinal) && listed.Actions.All(static d => d.Item.AssetId != 1));
		var fresh = Plan([SCard(1), SCard(2), SCard(3)], rules, received: id => id == 1 ? now.AddDays(-6) : old);
		Check("never: received 6 days ago (7-day rule) - protected", VerdictOf(fresh, 1) == GamerFarm.Core.SpareVerdict.Protected && WhyOf(fresh, 1).Contains("7 day", StringComparison.Ordinal));
		var aged = Plan([SCard(1), SCard(2), SCard(3)], rules, received: id => id == 1 ? now.AddDays(-8) : old);
		Check("never: received 8 days ago - fair game", Acted(VerdictOf(aged, 1)));
		var unseen = Plan([SCard(1), SCard(2)], rules, received: _ => null);
		Check("never: an item never seen before counts as just received", unseen.Actions.Count == 0 && unseen.Decisions.Any(static d => d.Verdict == GamerFarm.Core.SpareVerdict.Protected));
		var noDays = Plan([SCard(1), SCard(2)], new GamerFarm.Core.SpareRules { On = true, NewDays = 0 }, received: _ => null);
		Check("never: the days rule at 0 is off", noDays.Actions.Count == 1);
		var keptName = Plan([SCard(1), SCard(2), SCard(3, "Heavy"), SCard(4, "Heavy")], new GamerFarm.Core.SpareRules { On = true, KeepNames = GamerFarm.Core.Spare.Names("scout, Golden Wrench") });
		Check("never: an item on the keep list (any case)", keptName.Actions.Count == 1 && keptName.Actions[0].Item.Name == "Heavy");
		var keptGame = Plan([SCard(1), SCard(2), SCard(3, game: 440), SCard(4, game: 440)], new GamerFarm.Core.SpareRules { On = true, KeepGames = [440u] },
			new Dictionary<uint, int> { [G] = 5, [440] = 5 });
		Check("never: a whole game on the keep list", keptGame.Actions.Count == 1 && keptGame.Actions[0].Item.Game == G);
		var foils = Plan([SCard(1, foil: true), SCard(2, foil: true)], rules, foilLevels: new Dictionary<uint, int> { [G] = 1 });
		Check("never: foil cards while foils are off", foils.Actions.Count == 0 && foils.Decisions.Any(static d => d.Verdict == GamerFarm.Core.SpareVerdict.Protected));
		var foilsOn = Plan([SCard(1, foil: true), SCard(2, foil: true)], new GamerFarm.Core.SpareRules { On = true, Foils = true }, foilLevels: new Dictionary<uint, int> { [G] = 1 });
		Check("spare: foils switched on, foil badge made - the extra foil is spare", foilsOn.Actions.Count == 1);
		var locked = Plan([SCard(1, tradable: false), SCard(2), SCard(3)], rules);
		Check("never: a trade-locked item", VerdictOf(locked, 1) == GamerFarm.Core.SpareVerdict.Protected && WhyOf(locked, 1) == "trade-locked");

		// ── the price limit, just under and just over, and prices that aren't known
		GamerFarm.Core.SparePlan Priced(int cents) => Plan([SCard(1), SCard(2)], rules, price: _ => new GamerFarm.Core.MarketPrice(cents, now.AddMinutes(-1), cents, 20));
		Check("price limit: worth 0.24 (limit 0.25) - acted on", Acted(Priced(24).Actions.Single().Verdict));
		Check("price limit: worth exactly 0.25 - acted on (not more than)", Priced(25).Actions.Count == 1);
		var over = Priced(26);
		Check("price limit: worth 0.26 - never touched", over.Actions.Count == 0 && over.Count(GamerFarm.Core.SpareVerdict.OverLimit) == 1
			&& over.Decisions.Single(static d => d.Verdict == GamerFarm.Core.SpareVerdict.OverLimit).Why.ToEnglish() == "worth 0.26 - over your price limit, never touched");
		Check("price limit: in the account's currency, from the setting", GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig { SpareMaxPrice = 1.5f }).MaxPriceCents == 150
			&& GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()).MaxPriceCents == 25);
		var unknown = Plan([SCard(1), SCard(2)], rules, price: _ => null);
		Check("unpriced: no known price - kept", unknown.Actions.Count == 0 && unknown.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 1);
		var stale = Plan([SCard(1), SCard(2)], rules, price: _ => new GamerFarm.Core.MarketPrice(10, now.AddHours(-25), 10, 20));
		Check("unpriced: a price older than 24 hours - kept", stale.Actions.Count == 0 && stale.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 1);
		var fresh23 = Plan([SCard(1), SCard(2)], rules, price: _ => new GamerFarm.Core.MarketPrice(10, now.AddHours(-23), 10, 20));
		Check("unpriced: 23 hours old is still fresh", fresh23.Actions.Count == 1);
		var nobody = Plan([SCard(1), SCard(2)], rules, price: _ => new GamerFarm.Core.MarketPrice(0, now));
		Check("nobody sells it: it can't be sold, so with gems allowed it becomes gems", nobody.Count(GamerFarm.Core.SpareVerdict.Gems) == 1 && nobody.Count(GamerFarm.Core.SpareVerdict.Sell) == 0,
			string.Join(" | ", nobody.Decisions.Select(static d => d.Why.ToEnglish())));
		var nobodySellOnly = Plan([SCard(1), SCard(2)], rules with { Action = 2 }, price: _ => new GamerFarm.Core.MarketPrice(0, now));
		Check("nobody sells it: set to sell only - no price, kept", nobodySellOnly.Actions.Count == 0 && nobodySellOnly.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 1);

		// ── gems or sell: the margin math
		Check("margin: 40 gems at 300 a sack are worth 12 cents", GamerFarm.Core.Spare.GemsWorth(40, 300) == 12m);
		Check("gems or sell: selling 10 against gems worth 9 - sold (a cent more)", GamerFarm.Core.Spare.SellingPays(9m, 10));
		Check("gems or sell: selling 10 against gems worth 9.01 - gems (not a whole cent more)", !GamerFarm.Core.Spare.SellingPays(9.01m, 10));
		Check("gems or sell: selling 10 against gems worth 10 or 12 - gems", !GamerFarm.Core.Spare.SellingPays(10m, 10) && !GamerFarm.Core.Spare.SellingPays(12m, 10));
		// Worth 10: listed at 9 (a cent under), the seller gets 7 after Steam's fees. 7 x 1.2 = 8.4.
		Check("fees: a 9-cent listing pays 7", GamerFarm.Core.Seller.ReceiveFor(9) == 7);
		var gemsWin = Plan([SCard(1), SCard(2)], rules, sack: 300);   // 40 gems = 12 cents > 8.4
		Check("best: gems worth 12 vs 7 from selling - turned into gems", gemsWin.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Gems
			&& gemsWin.Actions[0].GemValue == 40, gemsWin.Actions[0].Why.ToEnglish());
		var sellWin = Plan([SCard(1), SCard(2)], rules, sack: 150);   // 40 gems = 6 cents: selling pays a cent more
		Check("best: gems worth 6 vs 7 from selling - sold", sellWin.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Sell
			&& sellWin.Actions[0].ListCents == 9 && sellWin.Actions[0].ReceiveCents == 7);
		var noSack = Plan([SCard(1), SCard(2)], rules, sack: null);
		Check("best: the price of gems unknown - kept, never a guess", noSack.Actions.Count == 0 && noSack.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 1);
		var noGemValue = Plan([SCard(1), SCard(2)], rules, gems: _ => null);
		Check("best: its gem value unknown - kept", noGemValue.Actions.Count == 0 && noGemValue.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 1);
		var noGems = Plan([SCard(1), SCard(2)], rules, gems: _ => 0);
		Check("best: no gems for it - sold", noGems.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Sell);
		var gemsOnly = Plan([SCard(1), SCard(2)], new GamerFarm.Core.SpareRules { On = true, Action = 1 }, sack: null);
		var gemsOnlyPriced = Plan([SCard(1), SCard(2)], new GamerFarm.Core.SpareRules { On = true, Action = 1 });
		Check("gems only: gems once the sack price says they're worth what selling pays - not before",
			(gemsOnly.Actions.Count == 0) && (gemsOnly.Count(GamerFarm.Core.SpareVerdict.Unpriced) == 1) && (gemsOnlyPriced.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Gems));
		var sellOnly = Plan([SCard(1), SCard(2)], new GamerFarm.Core.SpareRules { On = true, Action = 2 }, sack: 900);
		Check("sell only: sold even when gems would pay more", sellOnly.Actions.Single().Verdict == GamerFarm.Core.SpareVerdict.Sell);
		var keepAll = Plan([SCard(1), SCard(2)], new GamerFarm.Core.SpareRules { On = true, Action = 3 });
		Check("keep everything: only reported", keepAll.Actions.Count == 0 && keepAll.Count(GamerFarm.Core.SpareVerdict.Keep) == 1);
		var strategy = Plan([SCard(1), SCard(2)], new GamerFarm.Core.SpareRules { On = true, Action = 2, SellPrice = 1 });
		Check("selling price: the same as the cheapest", strategy.Actions[0].ListCents == 10);
		int? LP(int lowest, int? median, int strategy) => GamerFarm.Core.ListingPrice.For(new GamerFarm.Core.MarketPrice(lowest, now, median, 20), strategy, 50).Cents;
		Check("selling price: the median when known - and with none it's kept, never the cheapest instead",
			LP(10, 14, 2) == 14 && LP(10, null, 2) == null && LP(3, 3, 0) == 3 && LP(10, null, 0) == null);
		var mixed = Plan([SCard(1), SCard(2), SCard(3), SCard(4, "Heavy"), SCard(5, "Heavy"), new(60, G, GamerFarm.Core.SpareKind.Background, $"{G}-Sky", "Sky", true, true), new(61, G, GamerFarm.Core.SpareKind.Background, $"{G}-Sky", "Sky", true, true)], rules);
		Check("one decision per item - nothing decided twice", mixed.Decisions.Count == 7 && mixed.Decisions.Select(static d => d.Item.AssetId).Distinct().Count() == 7);

		// ── doing it: the first run is preview-only, then caps, one at a time
		var fake = new FakeSpareSteam();
		var ledger = GamerFarm.Core.SpareLedger.Load("harness-spare");
		DateTime localNow = new(2026, 10, 11, 15, 0, 0, DateTimeKind.Local);
		var many = Plan([.. Enumerable.Range(1, 12).Select(i => SCard((ulong) i))], new GamerFarm.Core.SpareRules { On = true, PerRun = 50 });
		var first = await GamerFarm.Core.SpareRun.ActAsync(many, new GamerFarm.Core.SpareRules { On = true, PerRun = 50 }, ledger, fake, "harness-spare", () => localNow, CancellationToken.None);
		Check("first run: while it isn't turned on nothing is converted or sold", fake.Ground.Count == 0 && fake.Sold.Count == 0 && first.Stopped?.ToEnglish().Contains("Spare items is off", StringComparison.Ordinal) == true);
		ledger.Approved = true;
		var capped = await GamerFarm.Core.SpareRun.ActAsync(many, new GamerFarm.Core.SpareRules { On = true, PerRun = 50, DailyItems = 10, DailyValueCents = 10_000 }, ledger, fake, "harness-spare", () => localNow, CancellationToken.None);
		Check("caps: the daily count cap (10) stops it", fake.Ground.Count == 10 && capped.Stopped?.ToEnglish().Contains("10 item", StringComparison.Ordinal) == true, $"{fake.Ground.Count}");
		var again = await GamerFarm.Core.SpareRun.ActAsync(many, new GamerFarm.Core.SpareRules { On = true, PerRun = 50, DailyItems = 10, DailyValueCents = 10_000 }, ledger, fake, "harness-spare", () => localNow.AddHours(2), CancellationToken.None);
		Check("caps: later the same day, nothing more", fake.Ground.Count == 10 && again.GemItems == 0);
		await GamerFarm.Core.SpareRun.ActAsync(many, new GamerFarm.Core.SpareRules { On = true, PerRun = 50, DailyItems = 10, DailyValueCents = 10_000 }, ledger, fake, "harness-spare", () => localNow.AddDays(1), CancellationToken.None);
		Check("caps: a new day starts the count again", fake.Ground.Count == 20, $"{fake.Ground.Count}");

		var valueLedger = GamerFarm.Core.SpareLedger.Load("harness-spare-value");
		valueLedger.Approved = true;
		var fake2 = new FakeSpareSteam();
		var dear = Plan([SCard(1, "A"), SCard(2, "A"), SCard(3, "B"), SCard(4, "B"), SCard(5, "C"), SCard(6, "C")], new GamerFarm.Core.SpareRules { On = true, Action = 1 },
			price: i => new GamerFarm.Core.MarketPrice(i.Name switch { "A" => 25, "B" => 20, _ => 5 }, now.AddMinutes(-1)), gems: _ => 100);
		await GamerFarm.Core.SpareRun.ActAsync(dear, new GamerFarm.Core.SpareRules { On = true, PerRun = 10, DailyItems = 10, DailyValueCents = 30 }, valueLedger, fake2, "harness-spare-value", () => localNow, CancellationToken.None);
		Check("caps: the daily value cap ($0.30) - the 25-cent one, then the 5-cent one that still fits, not the 20", fake2.Ground.Order().SequenceEqual([1ul, 5ul]) && valueLedger.DoneCents == 30,
			string.Join(",", fake2.Ground));
		Check("caps: the value cap default is 1.00 a day", GamerFarm.Core.SpareRules.From(new GamerFarm.Config.BotConfig()).DailyValueCents == 100);

		var fake3 = new FakeSpareSteam();
		var perRunLedger = GamerFarm.Core.SpareLedger.Load("harness-spare-run");
		perRunLedger.Approved = true;
		await GamerFarm.Core.SpareRun.ActAsync(many, new GamerFarm.Core.SpareRules { On = true, PerRun = 5 }, perRunLedger, fake3, "harness-spare-run", () => localNow, CancellationToken.None);
		Check("caps: at most 'items at a time' in one look", fake3.Ground.Count == 5 && fake3.Pauses == 4);
		var twice = new GamerFarm.Core.SparePlan([.. many.Actions.Take(2), .. many.Actions.Take(2)]);
		var fake4 = new FakeSpareSteam();
		var twiceLedger = GamerFarm.Core.SpareLedger.Load("harness-spare-twice");
		twiceLedger.Approved = true;
		await GamerFarm.Core.SpareRun.ActAsync(twice, new GamerFarm.Core.SpareRules { On = true, PerRun = 10 }, twiceLedger, fake4, "harness-spare-twice", () => localNow, CancellationToken.None);
		Check("never double-handled: an item listed twice in a plan is turned into gems once", fake4.Ground.Count == 2 && fake4.Ground.Distinct().Count() == 2);
		var both = new GamerFarm.Core.SparePlan([.. sellWin.Actions.Select(static d => d with { Verdict = GamerFarm.Core.SpareVerdict.Gems, GemValue = 40 }), .. sellWin.Actions]);
		var fake5 = new FakeSpareSteam();
		var bothLedger = GamerFarm.Core.SpareLedger.Load("harness-spare-both");
		bothLedger.Approved = true;
		await GamerFarm.Core.SpareRun.ActAsync(both, new GamerFarm.Core.SpareRules { On = true, PerRun = 10 }, bothLedger, fake5, "harness-spare-both", () => localNow, CancellationToken.None);
		Check("never double-handled: an item both 'gems' and 'sell' is only turned into gems, never also listed", fake5.Ground.Count == 1 && fake5.Sold.Count == 0);
		var fake6 = new FakeSpareSteam();
		var sellLedger = GamerFarm.Core.SpareLedger.Load("harness-spare-sell");
		sellLedger.Approved = true;
		var sells = Plan([SCard(1), SCard(2), SCard(3, "Heavy"), SCard(4, "Heavy")], rules, sack: 100);
		var sold = await GamerFarm.Core.SpareRun.ActAsync(sells, new GamerFarm.Core.SpareRules { On = true, PerRun = 10 }, sellLedger, fake6, "harness-spare-sell", () => localNow, CancellationToken.None);
		Check("selling: the spares to sell go to the market together, once", fake6.SellCalls == 1 && fake6.Sold.Count == 2 && sold.Sold == 2 && fake6.Ground.Count == 0);
		var fake7 = new FakeSpareSteam { Refuse = true };
		var refuseLedger = GamerFarm.Core.SpareLedger.Load("harness-spare-refuse");
		refuseLedger.Approved = true;
		var refused = await GamerFarm.Core.SpareRun.ActAsync(many, new GamerFarm.Core.SpareRules { On = true, PerRun = 10 }, refuseLedger, fake7, "harness-spare-refuse", () => localNow, CancellationToken.None);
		Check("refused: Steam refusing one stops the look and isn't counted", fake7.Tries == 1 && refuseLedger.DoneItems == 0 && refused.Stopped != null);
		var fake8 = new FakeSpareSteam { Busy = [1, 2] };
		var busyLedger = GamerFarm.Core.SpareLedger.Load("harness-spare-busy");
		busyLedger.Approved = true;
		await GamerFarm.Core.SpareRun.ActAsync(Plan([SCard(1), SCard(2), SCard(3)], rules), new GamerFarm.Core.SpareRules { On = true, PerRun = 10 }, busyLedger, fake8, "harness-spare-busy", () => localNow, CancellationToken.None);
		Check("claimed: an item a send is moving that very moment is left out", fake8.Ground.Count == 0 && fake8.Released.Count == 0);
		Check("logged: the items a look turned into gems are told to the chats - one message a look, each item by name in it",
			heard.Any(static h => (h.Topic == GamerFarm.Topic.Items) && h.Text.Contains("item(s) into", StringComparison.Ordinal) && h.Text.Contains("Scout (", StringComparison.Ordinal))
			&& !heard.Any(static h => (h.Topic == GamerFarm.Topic.Items) && h.Text.StartsWith("turned ", StringComparison.Ordinal)));

		// ── the ledger: first seen, the ok and today's counts survive a restart
		var seen = GamerFarm.Core.SpareLedger.Load("harness-seen");
		seen.Observe([10, 11], now.AddDays(-3));
		seen.Observe([11, 12], now);
		seen.Approved = true;
		seen.Count(7, localNow);
		seen.Save();
		GamerFarm.Core.SpareLedger.ForgetLoaded();   // as after a restart
		var read = GamerFarm.Core.SpareLedger.Load("harness-seen");
		Check("ledger: first seen kept, gone ones forgotten, new ones from now - what the first look found counts as old", read.Received(10) == null
			&& read.Received(11) < now.AddYears(-10) && read.Received(12) == now);
		Check("ledger: 'gems ok' and today's count survive a restart", read.Approved && read.DoneItems == 1 && read.DoneCents == 7);
		Check("ledger: another account's ok is its own", !GamerFarm.Core.SpareLedger.Load("harness-other").Approved);
		var lookCopy = GamerFarm.Core.SpareLedger.Load("harness-race");   // a look holds this while it prices, for minutes
		GamerFarm.Core.SpareLedger.Load("harness-race").Approved = true;    // 'gems ok' typed meanwhile
		lookCopy.Count(5, localNow);
		lookCopy.Save();                                                      // the look saves at the end
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		Check("ledger: 'gems ok' typed while a look is running isn't undone when the look saves", GamerFarm.Core.SpareLedger.Load("harness-race").Approved);
		File.Delete(Path.Combine(tmpRoot, "config", "state", "spare-harness-race.json"));   // the account removed (its files go)
		Check("ledger: an account removed and added again by the same name starts over - no ok carried across", !GamerFarm.Core.SpareLedger.Load("harness-race").Approved);

		// ── the first preview goes to the log and the chats once, and says how to say ok
		var look = new GamerFarm.Core.SpareRun.Look(gemsWin, 1, [], new HashSet<ulong>(), GamerFarm.Core.SpareLedger.Load("harness-preview"), rules);
		heard.Clear();
		GamerFarm.Core.SpareRun.PostPreviewOnce("harness-preview", look);
		GamerFarm.Core.SpareRun.PostPreviewOnce("harness-preview", look);
		Check("first run: the preview is posted once, to the chats too, saying how to turn it on", heard.Count(static h => h.Topic == GamerFarm.Topic.Items) == 1
			&& heard[0].Text.Contains("turn Spare items on in its settings", StringComparison.Ordinal) && GamerFarm.Core.SpareLedger.Load("harness-preview").PreviewPosted, string.Join(" | ", heard.Select(static h => h.Text)));
		string preview = GamerFarm.Core.SpareRun.Preview("harness-preview", new GamerFarm.Core.SpareRun.Look(Plan([SCard(1), SCard(2), SCard(3, "Heavy"), SCard(4, "Heavy")], rules,
			price: i => new GamerFarm.Core.MarketPrice(i.Name == "Heavy" ? 80 : 10, now, i.Name == "Heavy" ? 80 : 10, 20)), 1, [], new HashSet<ulong>(), GamerFarm.Core.SpareLedger.Load("harness-preview2"), rules));
		Check("preview: says what it would do and why - never the items over the limit - and that nothing happens before it's turned on",
			preview.Contains("1 to gems", StringComparison.Ordinal) && !preview.Contains("0.80", StringComparison.Ordinal)
			&& preview.Contains("Nothing happens on harness-preview until Spare items is turned on.", StringComparison.Ordinal), preview);

		// ── gems afterwards
		Check("gems: automatic is sacks on a human-mode account, loose on a robot",
			GamerFarm.Core.SpareRun.GemsChoice(new GamerFarm.Config.BotConfig { LegitMode = true }) == 2 && GamerFarm.Core.SpareRun.GemsChoice(new GamerFarm.Config.BotConfig()) == 1);
		GamerFarm.Core.SpareItem gemStack = new(70, 753, GamerFarm.Core.SpareKind.Gems, "753-Gems", "Gems", true, false, 2500);
		GamerFarm.Core.SpareItem lockedGems = new(71, 753, GamerFarm.Core.SpareKind.Gems, "753-Gems", "Gems", false, false, 9000);
		GamerFarm.Core.SpareItem sackStack = new(72, 753, GamerFarm.Core.SpareKind.GemSack, "753-Sack of Gems", "Sack of Gems", true, true, 2);
		var gemFake = new FakeSpareSteam();
		var gemLedger = GamerFarm.Core.SpareLedger.Load("harness-gems");
		gemLedger.Approved = true;   // gems afterwards only happen with Spare items on
		await GamerFarm.Core.SpareRun.GemsAfterAsync([gemStack, lockedGems, sackStack], 2, 0, "", gemFake, _ => null, rules, gemLedger, () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: 2,500 tradable gems pack into 2 sacks, the untradable ones stay loose", gemFake.Packed.SequenceEqual([(70ul, 2)]), string.Join(",", gemFake.Packed));
		gemFake.Packed.Clear();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([gemStack], 2, 600, "", gemFake, _ => null, rules, gemLedger, () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: keeping 600 loose packs only 1 sack", gemFake.Packed.SequenceEqual([(70ul, 1)]));

		// ── 2.1.2 (PR #14, killerboyyy777): several stacks - Steam's exchange takes one asset a call, so each stack packs its own
		GamerFarm.Core.SpareItem Stack(ulong id, uint amount, bool tradable = true) =>
			new(id, 753, GamerFarm.Core.SpareKind.Gems, "753-Gems", "Gems", tradable, false, amount);
		var gemPacks = new FakeSpareSteam();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([Stack(80, 1200), Stack(81, 1100), Stack(82, 9000, tradable: false)], 2, 0, "", gemPacks,
			_ => null, rules, gemLedger, () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: every tradable stack with 1000+ packs its own sack, untradable gems stay loose",
			gemPacks.Packed.SequenceEqual([(80ul, 1), (81ul, 1)]), string.Join(",", gemPacks.Packed));
		Check("gems: on a robot account two packs are a few seconds apart, not back to back", gemPacks.Pauses == 1, $"{gemPacks.Pauses}");

		gemPacks.Packed.Clear();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([Stack(83, 800), Stack(84, 1500)], 2, 1000, "", gemPacks, _ => null, rules, gemLedger,
			() => localNow, "harness-gems", CancellationToken.None);
		Check("gems: keeping 1000 is one reserve across the stacks, not one per stack", gemPacks.Packed.SequenceEqual([(84ul, 1)]), string.Join(",", gemPacks.Packed));

		gemPacks.Packed.Clear();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([gemStack, Stack(85, 1200)], 2, 600, "", gemPacks, _ => null, rules, gemLedger,
			() => localNow, "harness-gems", CancellationToken.None);
		Check("gems: the reserve comes first out of what no sack could use - 2,500 and 1,200 keeping 600 still pack 2 and 1",
			gemPacks.Packed.SequenceEqual([(70ul, 2), (85ul, 1)]), string.Join(",", gemPacks.Packed));

		gemPacks.Packed.Clear();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([Stack(86, 2100), Stack(87, 1100), Stack(88, 900)], 2, 0, "", gemPacks,
			_ => null, rules, gemLedger, () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: a stack's remainder under 1000 stays in that stack - Steam can't join two stacks into a sack",
			gemPacks.Packed.SequenceEqual([(86ul, 2), (87ul, 1)]), string.Join(",", gemPacks.Packed));

		gemPacks.Packed.Clear();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([Stack(89, 600), Stack(90, 570), Stack(91, 1000, tradable: false)], 2, 0, "", gemPacks,
			_ => null, rules, gemLedger, () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: 1170 split into two stacks packs nothing - no call asks for more than the asset it names holds",
			gemPacks.Packed.Count == 0, string.Join(",", gemPacks.Packed));

		gemPacks.Packed.Clear();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([Stack(92, 2100), Stack(93, 1100)], 2, 0, "", gemPacks, _ => null, rules, gemLedger,
			() => localNow, "harness-gems", CancellationToken.None, new GamerFarm.Core.LookBudget(1, false));
		Check("gems: a human-mode look with one action left packs one stack, then stops", gemPacks.Packed.SequenceEqual([(92ul, 2)]), string.Join(",", gemPacks.Packed));

		var ending = new FakeSpareSteamDayEnds();
		ending.Allowed = () => ending.Packed.Count == 0;
		await GamerFarm.Core.SpareRun.GemsAfterAsync([Stack(94, 1100), Stack(95, 1100)], 2, 0, "", ending, _ => null, rules, gemLedger,
			() => localNow, "harness-gems", CancellationToken.None);
		Check("gems: human mode ending between two stacks stops the second pack", ending.Packed.SequenceEqual([94ul]), string.Join(",", ending.Packed));

		var gemRefused = new FakeSpareSteam { FailPackOn = [96ul] };
		List<string> packLines = [];
		void SawPack(GamerFarm.Log.Entry e) {
			if (e.Source == "harness-gems") {
				lock (packLines) { packLines.Add(e.Said.ToEnglish()); }
			}
		}
		GamerFarm.Log.Written += SawPack;
		try {
			await GamerFarm.Core.SpareRun.GemsAfterAsync([Stack(96, 1100), Stack(97, 1100)], 2, 0, "", gemRefused, _ => null, rules, gemLedger,
				() => localNow, "harness-gems", CancellationToken.None);
		} finally {
			GamerFarm.Log.Written -= SawPack;
		}
		Check("gems: a refused pack is logged once, with Steam's reason, and the later stacks are left alone",
			gemRefused.Packed.SequenceEqual([(96ul, 1)]) && packLines.Count == 1 && packLines[0].Contains("couldn't pack gems into sacks: steam said no", StringComparison.Ordinal),
			string.Join(" | ", packLines));

		// The split itself: never more from a stack than it holds, the reserve always kept, and no sack lost that keeping it doesn't cost.
		int SacksOf(uint[] amounts, int keep) => GamerFarm.Core.SpareRun.SacksFrom([.. amounts.Select((a, i) => Stack((ulong) (500 + i), a))], keep).Sum(static p => p.Sacks);
		Check("gems: 1,500 and 1,999 keeping 600 - 2 sacks (taking it all from the smaller stack lost one)", SacksOf([1500, 1999], 600) == 2, $"{SacksOf([1500, 1999], 600)}");
		Check("gems: 3,000 and 2,000 keeping 2,500 - 2 sacks, the rest kept", SacksOf([3000, 2000], 2500) == 2, $"{SacksOf([3000, 2000], 2500)}");
		var fuzz = new Random(212);
		string? splitWrong = null;

		for (int round = 0; (round < 3000) && (splitWrong == null); round++) {
			uint[] amounts = [.. Enumerable.Range(0, fuzz.Next(0, 5)).Select(_ => (uint) fuzz.Next(0, 4000))];
			int keep = fuzz.Next(0, 3) == 0 ? 0 : fuzz.Next(0, 6000);
			List<GamerFarm.Core.SpareItem> stacks = [.. amounts.Select((a, i) => Stack((ulong) (600 + i), a))];
			List<(GamerFarm.Core.SpareItem Stack, int Sacks)> split = GamerFarm.Core.SpareRun.SacksFrom(stacks, keep);
			long total = amounts.Sum(static a => (long) a), packedGems = split.Sum(static p => p.Sacks * 1000L);
			long whole = amounts.Sum(static a => (long) (a / 1000)), spare = amounts.Sum(static a => (long) (a % 1000));
			long best = Math.Max(0, whole - (keep <= spare ? 0 : (keep - spare + 999) / 1000));

			if (split.Any(static p => (p.Sacks <= 0) || (p.Sacks * 1000L > p.Stack.Amount)) || (split.Select(static p => p.Stack.AssetId).Distinct().Count() != split.Count)
				|| (total - packedGems < Math.Min(keep, total)) || (split.Sum(static p => p.Sacks) != best)) {
				splitWrong = $"[{string.Join(",", amounts)}] keep {keep}: {string.Join(",", split.Select(static p => $"{p.Stack.AssetId}x{p.Sacks}"))} best {best}";
			}
		}

		Check("gems: any stacks, any reserve - each pack within its stack, the reserve kept, as many sacks as keeping it allows", splitWrong == null, splitWrong ?? "");
		gemFake.Packed.Clear();
		await GamerFarm.Core.SpareRun.GemsAfterAsync([gemStack, sackStack], 1, 0, "main", gemFake, _ => null, rules, gemLedger, () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: kept loose - nothing packed, sent or sold", gemFake.Packed.Count == 0 && gemFake.Sent.Count == 0 && gemFake.Sold.Count == 0);
		await GamerFarm.Core.SpareRun.GemsAfterAsync([gemStack, sackStack], 2, 0, "main", gemFake, _ => null, rules, gemLedger, () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: sacks kept - never sent or sold", gemFake.Sent.Count == 0 && gemFake.Sold.Count == 0);
		await GamerFarm.Core.SpareRun.GemsAfterAsync([sackStack], 3, 0, "main", gemFake, _ => null, rules, gemLedger, () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: send the sacks - to the account named", gemFake.Sent.SequenceEqual([("main", 72ul)]));
		GamerFarm.Core.SpareLedger GemsOnLedger(string name) { var l = GamerFarm.Core.SpareLedger.Load(name); l.Approved = true; return l; }
		var sackSale = new GamerFarm.Core.SpareDecision(sackStack, GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("sack of gems"), 40, 0, 39, 34);
		await GamerFarm.Core.SpareRun.GemsAfterAsync([sackStack], 4, 0, "", gemFake, _ => sackSale, new GamerFarm.Core.SpareRules { On = true, DailyValueCents = 30 }, GemsOnLedger("harness-gems-cap"), () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: selling a sack still keeps to the daily value cap", gemFake.Sold.Count == 0);
		await GamerFarm.Core.SpareRun.GemsAfterAsync([sackStack], 4, 0, "", gemFake, _ => sackSale, rules, GemsOnLedger("harness-gems-sell"), () => localNow, "harness-gems", CancellationToken.None);
		Check("gems: sell the sacks - one a look", gemFake.Sold.SequenceEqual([72ul]));

		// ── booster packs: open or keep
		GamerFarm.Core.SpareItem Pack(ulong id, uint game = G, bool tradable = true) => new(id, game, GamerFarm.Core.SpareKind.BoosterPack, $"{game}-Fake Booster Pack", "Fake Booster Pack", tradable, true);
		var packPrices = new GamerFarm.Core.Spare.PackPrices(new GamerFarm.Core.MarketPrice(30, now.AddMinutes(-5)), [12, 20, 15], now.AddMinutes(-5));
		List<GamerFarm.Core.Spare.PackDecision> Packs(int choice, GamerFarm.Core.Spare.PackPrices? p, Func<ulong, DateTime?>? came = null, HashSet<ulong>? busy = null, uint[]? never = null, int days = 7) =>
			GamerFarm.Core.Spare.PlanPacks([Pack(80), SCard(1), SCard(2)], choice, days, never ?? [], came ?? (_ => old), busy ?? [], _ => p, 24, now);
		// Cards 12/20/15 pay 10/17/13 after fees - three of them about 40; the 30-cent pack pays 26.
		Check("packs: worth more - cards about 0.40 vs the pack 0.26, opened", Packs(1, packPrices).Single().Open);
		var dearPack = new GamerFarm.Core.Spare.PackPrices(new GamerFarm.Core.MarketPrice(90, now), [12, 20, 15], now);
		var keptPack = Packs(1, dearPack).Single();
		Check("packs: worth more sealed - kept, and said why", !keptPack.Open && keptPack.Disposable && keptPack.Why.ToEnglish().StartsWith("worth more sealed", StringComparison.Ordinal), keptPack.Why.ToEnglish());
		Check("packs: no price known - kept shut", !Packs(1, null).Single().Open);
		Check("packs: a price older than 24 hours - kept shut", !Packs(1, packPrices with { At = now.AddHours(-30) }).Single().Open);
		Check("packs: a card nobody sells (price unknown) - kept shut", !Packs(1, packPrices with { Cards = [12, 0, 15] }).Single().Open);
		Check("packs: 'always' opens without asking the market", Packs(2, null).Single().Open);
		Check("packs: 'never' keeps them", !Packs(0, packPrices).Single().Open);
		Check("packs: received 3 days ago (7-day rule) - kept, even on always", !Packs(2, packPrices, came: _ => now.AddDays(-3)).Single().Open
			&& !Packs(2, packPrices, came: _ => now.AddDays(-3)).Single().Disposable);
		Check("packs: never seen before counts as new", !Packs(2, packPrices, came: _ => null).Single().Open);
		Check("packs: the days rule at 0 is off", Packs(2, packPrices, came: _ => null, days: 0).Single().Open);
		Check("packs: on the market or in a trade offer - never opened, never sold or sent", Packs(2, packPrices, busy: [80]).Single() is { Open: false, Disposable: false });
		Check("packs: a game on the never-open list stays sealed", Packs(2, packPrices, never: [G]).Single() is { Open: false, Disposable: true });
		// Choice 1: "only when the cards are worth more" opens on the AVERAGE pull (three random cards, each 1% a foil).
		// Card cents 12/20/15 pay 10/17/13 after fees; a 30-cent pack pays 26 - the 3 cards' average is about 40, opened.
		Check("packs: a foil in the pull does not stop the average from deciding", Packs(1, packPrices with { CardsFoil = [40] }).Single().Open);
		// Choice 3: "even when only the cheapest three are worth more" opens on the WORST pull - 3 x the cheapest card.
		Check("packs: choice 3 opens when even the three cheapest cards beat the pack (3x 10 > 26)",
			Packs(3, packPrices).Single() is { Open: true, Why: { } w } && w.ToEnglish().Contains("cheapest", StringComparison.Ordinal));
		Check("packs: choice 3 keeps a pack that beats even its cheapest three (3x 10 vs 0.79)", !Packs(3, dearPack).Single().Open);
		Check("packs: choice 4 opens when either the worst or the average beats the pack", Packs(4, packPrices).Single().Open);
		Check("packs: choice 4 keeps when the cheapest three and the average are both worth less than a dear pack", !Packs(4, dearPack).Single().Open);
		Check("packs: always and never still win over the new choices", Packs(2, null).Single().Open && !Packs(0, packPrices).Single().Open);
		Check("packs: a choice left out by a card nobody sells stays shut", Packs(3, packPrices with { Cards = [12, 0, 15] }).Single() is { Open: false, Disposable: false });

		// ── the booster worth maths, on its own (buying and selling both use it) ──
		Check("packs maths: the worst pull is three times the cheapest card", GamerFarm.Core.BoosterMath.Guarantee([5, 7, 9]) == 15);
		Check("packs maths: no card priced - no worst pull", GamerFarm.Core.BoosterMath.Guarantee([]) == 0);
		Check("packs maths: the average of three equal cards is just their sum", GamerFarm.Core.BoosterMath.Average([10, 10, 10], []) == 30);
		Check("packs maths: when no foil price is known the average is the plain three cards", GamerFarm.Core.BoosterMath.Average([10, 20, 30], []) == GamerFarm.Core.BoosterMath.Average([10, 20, 30], [10, 20, 30]));
		Check("packs maths: the foil is a 1% chance a PACK, not a card - three 1.00 cards with 2.00 foils average 3.01, never 3.03",
			(GamerFarm.Core.BoosterMath.Average([100], [200]) == 301) && (GamerFarm.Core.BoosterMath.FoilChance == 0.01));
		Check("packs maths: a foil cheaper than its card pulls the average down - never up", GamerFarm.Core.BoosterMath.Average([100], [50]) == 299);

		var packFake = new FakeSpareSteam();
		var toOpen = GamerFarm.Core.Spare.PlanPacks([Pack(80), Pack(81), Pack(82), Pack(83)], 2, 7, [], _ => old, new HashSet<ulong> { 83 }, _ => null, 24, now);
		heard.Clear();
		int opened = await GamerFarm.Core.SpareRun.OpenAsync([.. toOpen, .. toOpen], packFake, "harness-packs", 2, CancellationToken.None);
		Check("packs: opened one by one, at most the number asked, each once", opened == 2 && packFake.Unpacked.SequenceEqual([80ul, 81ul]) && packFake.Pauses == 1);
		Check("packs: each opened pack is told with what came out - both in one message", heard.Count(static h => h.Topic == GamerFarm.Topic.Items) == 1
			&& System.Text.RegularExpressions.Regex.Matches(heard.Single(static h => h.Topic == GamerFarm.Topic.Items).Text, "Fake Card A, Fake Card B \\(foil\\), Fake Card C").Count == 2,
			string.Join(" | ", heard.Select(static h => h.Text)));

		var leftFake = new FakeSpareSteam();
		var packLedger = GamerFarm.Core.SpareLedger.Load("harness-unopened");
		var sealedOnes = GamerFarm.Core.Spare.PlanPacks([Pack(90), Pack(91), Pack(92, tradable: false), Pack(93)], 0, 7, [], id => id == 93 ? now : old, new HashSet<ulong>(), _ => null, 24, now);
		await GamerFarm.Core.SpareRun.UnopenedAsync(sealedOnes, 1, "main", leftFake, _ => null, rules, packLedger, () => localNow, CancellationToken.None);
		Check("unopened packs: nothing sent or sold before 'gems ok'", leftFake.Sent.Count == 0);
		packLedger.Approved = true;
		await GamerFarm.Core.SpareRun.UnopenedAsync(sealedOnes, 0, "main", leftFake, _ => null, rules, packLedger, () => localNow, CancellationToken.None);
		Check("unopened packs: 'keep' does nothing", leftFake.Sent.Count == 0 && leftFake.Sold.Count == 0);
		await GamerFarm.Core.SpareRun.UnopenedAsync(sealedOnes, 1, "main", leftFake, _ => null, rules, packLedger, () => localNow, CancellationToken.None);
		Check("unopened packs: sent - only tradable ones kept for a sendable reason, never a new one", leftFake.Sent.Select(static s => s.Asset).Order().SequenceEqual([90ul, 91ul]),
			string.Join(",", leftFake.Sent));
		var sellPackLedger = GamerFarm.Core.SpareLedger.Load("harness-unopened-sell");
		sellPackLedger.Approved = true;
		await GamerFarm.Core.SpareRun.UnopenedAsync(sealedOnes, 2, "", leftFake, p => new GamerFarm.Core.SpareDecision(p, GamerFarm.Core.SpareVerdict.Sell, new GamerFarm.Core.Said("worth more sealed"), 30, 0, 29, 25),
			new GamerFarm.Core.SpareRules { On = true, DailyItems = 1 }, sellPackLedger, () => localNow, CancellationToken.None);
		Check("unopened packs: sold - inside the daily caps", leftFake.Sold.Count == 1);

		// ── Steam's answers
		Check("steam: a gem value answer", GamerFarm.Core.SteamGems.ParseGooValue("""{"success":1,"goo_value":"40"}""") == 40
			&& GamerFarm.Core.SteamGems.ParseGooValue("""{"goo_value":15}""") == 15);
		Check("steam: a refusal or a page is no gem value", GamerFarm.Core.SteamGems.ParseGooValue("""{"success":2}""") == null
			&& GamerFarm.Core.SteamGems.ParseGooValue("<html>Sign In</html>") == null && GamerFarm.Core.SteamGems.ParseGooValue(null) == null);
		Check("steam: turned into gems - Valve's field with its trailing space", GamerFarm.Core.SteamGems.ParseGrind("""{"success":1,"goo_value_received ":40,"goo_value_total":"1040"}""") == (true, 40, null));
		Check("steam: a failed grind is a no", !GamerFarm.Core.SteamGems.ParseGrind("""{"success":16}""").Ok && !GamerFarm.Core.SteamGems.ParseGrind("""{"goo_value_received ":40}""").Ok
			&& !GamerFarm.Core.SteamGems.ParseGrind("""{"success":1}""").Ok && !GamerFarm.Core.SteamGems.ParseGrind("<html></html>").Ok);
		Check("steam: packing sacks - only success 1 is a yes", GamerFarm.Core.SteamGems.ParseExchange("""{"success":1}""").Ok
			&& !GamerFarm.Core.SteamGems.ParseExchange("""{"success":42}""").Ok && !GamerFarm.Core.SteamGems.ParseExchange("{}").Ok && !GamerFarm.Core.SteamGems.ParseExchange(null).Ok);
		var unpacked = GamerFarm.Core.SteamGems.ParseUnpack("""{"success":1,"rgItems":[{"image":"x","name":"Fake A","series":1,"foil":false},{"image":"y","name":"Fake B","series":1,"foil":true}]}""");
		Check("steam: an opened pack's cards, foils marked", unpacked.Ok && unpacked.Cards.SequenceEqual(["Fake A", "Fake B (foil)"]));
		Check("steam: a pack Steam didn't open is a no", !GamerFarm.Core.SteamGems.ParseUnpack("""{"success":2,"rgItems":[]}""").Ok && !GamerFarm.Core.SteamGems.ParseUnpack("""{"success":1}""").Ok);

		// ── reading the inventory
		string samples = Path.Combine(AppContext.BaseDirectory, "samples", "spare-items");
		var invDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(samples, "inventory.json")));
		var inv = new GamerFarm.Core.InventoryContents { Complete = true };
		foreach (var a in invDoc.RootElement.GetProperty("assets").EnumerateArray()) inv.Assets.Add(a.Clone());
		foreach (var d in invDoc.RootElement.GetProperty("descriptions").EnumerateArray()) inv.Descriptions[GamerFarm.Core.InventoryContents.KeyOf(d)] = d.Clone();
		var items = GamerFarm.Core.Spare.Read(inv);
		string Kinds() => string.Join(",", items.Select(static i => $"{i.AssetId}:{i.Kind}"));
		Check("inventory: every kind told apart by its tags (and the sticker by its type line)", Kinds() == "1001:Card,1002:Card,1003:FoilCard,1004:Background,1005:Emoticon,1006:Gems,1007:GemSack,1008:BoosterPack,1009:Other", Kinds());
		var scout = items[0];
		Check("inventory: game, market name, tradable and Steam's own gem action read", scout.Game == G && scout.Hash == "999990-Fake Scout" && scout.Tradable && scout.Marketable
			&& scout.GooType == 2 && scout.GooBorder == 0 && items[2].GooBorder == 1 && !items[3].Tradable && items[5].Amount == 2412);

		// ── prices: a market search is a US-dollar shortlist; the account's own currency comes from priceoverview
		GamerFarm.Core.SparePrices.Reset();
		string searchPage = File.ReadAllText(Path.Combine(samples, "search.json"));
		var asked = new List<string>();
		GamerFarm.Core.SparePrices.Get = (path, _) => { asked.Add(path); return Task.FromResult<(string?, bool)>((searchPage, true)); };
		bool pricedOk = await GamerFarm.Core.SparePrices.PriceGameAsync(G, CancellationToken.None);
		Check("prices: one search for the game, asked in US dollars - all it answers in", pricedOk && asked.Count == 1 && asked[0].Contains("category_Game=app_999990", StringComparison.Ordinal) && !asked[0].Contains("currency=", StringComparison.Ordinal), string.Join(" ", asked));
		Check("prices: the shortlist is never handed out as the account's price - nobody selling is, in any currency",
			GamerFarm.Core.SparePrices.Of(scout, 3) == null && GamerFarm.Core.SparePrices.Of(items[4], 3)?.Cents == 0 && GamerFarm.Core.SparePrices.ShortlistCents(scout) == 12);
		var packP = GamerFarm.Core.SparePrices.Pack(G);
		Check("prices: the pack's price and its set's plain cards, both from the one shortlist", packP?.Pack?.Cents == 30 && packP.Cards.Order().SequenceEqual([12, 20]));
		GamerFarm.Core.SparePrices.Get = (_, _) => Task.FromResult<(string?, bool)>(("""{"success":true,"lowest_price":"0,17€","volume":"9","median_price":"0,18€"}""", true));
		Check("prices: one item in the account's currency (euros)", await GamerFarm.Core.SparePrices.QuoteAsync(scout, 3, CancellationToken.None)
			&& GamerFarm.Core.SparePrices.Of(scout, 3) is { Cents: 17, Median: 18, Sales: 9 } && GamerFarm.Core.SparePrices.Of(scout, 20) == null);
		GamerFarm.Core.SparePrices.Get = (_, _) => Task.FromResult<(string?, bool)>((null, false));
		Check("prices: the market not answering keeps what was there", !await GamerFarm.Core.SparePrices.PriceGameAsync(G, CancellationToken.None) && GamerFarm.Core.SparePrices.Of(scout, 3)?.Cents == 17);
		GamerFarm.Core.SparePrices.Get = (_, _) => Task.FromResult<(string?, bool)>(("""{"success":true,"lowest_price":"0,41€","volume":"4,470","median_price":"0,41€"}""", true));
		Check("prices: a sack of gems, in the account's currency", await GamerFarm.Core.SparePrices.PriceSackAsync(3, CancellationToken.None) && GamerFarm.Core.SparePrices.Sack(3)?.Cents == 41 && GamerFarm.Core.SparePrices.Sack(20) == null);
		Check("prices: money as people write it", GamerFarm.Core.SparePrices.MoneyCents("$0.05") == 5 && GamerFarm.Core.SparePrices.MoneyCents("0,05€") == 5
			&& GamerFarm.Core.SparePrices.MoneyCents("CDN$ 1.23") == 123 && GamerFarm.Core.SparePrices.MoneyCents("R$ 1.234,56") == 123456
			&& GamerFarm.Core.SparePrices.MoneyCents("¥ 12") == 1200 && GamerFarm.Core.SparePrices.MoneyCents("--") == null);
		GamerFarm.Core.SparePrices.Reset();

		// ── badges: plain and foil apart; a refusal isn't "no badges"
		var badges = GamerFarm.Core.SpareBadges.Parse("""{"response":{"player_xp":100,"player_level":3,"badges":[{"badgeid":1,"appid":999990,"level":5,"border_color":0},{"badgeid":1,"appid":999990,"level":1,"border_color":1},{"badgeid":13,"level":3}]}}""");
		Check("badges: the plain and foil levels of a game", badges?.Levels[G] == 5 && badges.FoilLevels[G] == 1 && badges.Levels.Count == 1);
		Check("badges: a refusal is no answer, not 'no badges'", GamerFarm.Core.SpareBadges.Parse("""{"response":{}}""") == null && GamerFarm.Core.SpareBadges.Parse("<html>") == null);

		// ── settings, migration
		var defaults = new GamerFarm.Config.BotConfig();
		Check("settings: safe defaults - off, best of both, 0.25, 7 days, no foils, 10 a day, 1.00 a day, packs only when worth more",
			!defaults.SpareItems && defaults.SpareAction == 0 && Math.Abs(defaults.SpareMaxPrice - 0.25f) < 0.0001f && defaults.SpareNewDays == 7 && !defaults.SpareFoils
			&& defaults.SpareDailyItems == 10 && Math.Abs(defaults.SpareDailyValue - 1f) < 0.0001f && defaults.OpenBoosterPacks == 0 && defaults.BoosterUnopened == 0 && defaults.SpareGems == 0);
		string[] mine = ["SpareItems", "SpareAction", "SpareGems", "SpareGemsSendTo", "SpareKeepGems", "SpareMaxedBadgeCards", "SpareExtraCards", "SpareKeepCopies", "SpareFoils",
			"SpareBackgrounds", "SpareEmoticons", "SpareMaxPrice", "SpareNewDays", "SpareKeepItems", "SpareKeepGames", "SpareGemMarginPct",
			"SparePerRun", "SpareDailyItems", "SpareDailyValue", "SpareRunHours", "SpareGapSeconds", "SparePriceMaxAgeHours", "SpareSellPrice", "SpareRelistDays",
			"OpenBoosterPacks", "BoosterOpenNewDays", "BoosterNeverOpen", "BoosterUnopened", "BoosterSendTo", "BoosterCheckHours"];
		var missingDefs = mine.Where(static n => GamerFarm.Config.Settings.FindBot(n) is null || typeof(GamerFarm.Config.BotConfig).GetProperty(n) is null).ToList();
		Check("settings: every spare items and booster pack setting is listed, per account", missingDefs.Count == 0, string.Join(",", missingDefs));
		// 1.8.2: the money limits show without Show advanced once the switch is on; the rest of the numbers are advanced.
		Check("settings: the on/off switches come first (basic), the limits once it's on, the other numbers in Advanced",
			!GamerFarm.Config.Settings.FindBot("SpareItems")!.Advanced && !GamerFarm.Config.Settings.FindBot("OpenBoosterPacks")!.Advanced
			&& GamerFarm.Config.Settings.FindBot("SpareMaxPrice") is { Advanced: false, ShowWhen: "SpareItems=true" } && GamerFarm.Config.Settings.FindBot("SpareMinSale")!.Advanced
			&& GamerFarm.Config.Settings.FindBot("SpareItems")!.Part == "Spare items" && GamerFarm.Config.Settings.FindBot("BoosterUnopened")!.Part == "Booster packs");
		Check("settings: the old names are gone, 'SellDuplicates' still reaches spare items",
			GamerFarm.Config.Settings.FindBot("UnpackBoosterPacks") is null && GamerFarm.Config.Settings.FindBot("SellDuplicates")?.Name == "SpareItems");
		string help = await Commands.RunAsync(new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false }), "help SpareMaxPrice");
		Check("help: 'help SpareMaxPrice' explains it, with its unit", help.Contains("0.25", StringComparison.Ordinal) && help.Contains("currency", StringComparison.Ordinal), help);
		Check("settings: the price limit can't be set out of sane bounds",
			GamerFarm.Config.Settings.Apply(new GamerFarm.Config.BotConfig(), GamerFarm.Config.Settings.FindBot("SpareMaxPrice")!, "2000000") != null
			&& GamerFarm.Config.Settings.Apply(new GamerFarm.Config.BotConfig(), GamerFarm.Config.Settings.FindBot("SpareNewDays")!, "31") != null);

		var human = new GamerFarm.Config.BotConfig { SellDuplicates = true, LegitMode = true };
		bool changed = GamerFarm.Config.ConfigStore.MigrateSpare(human, "harness-human");
		Check("migration: Sell duplicate cards on - spare items starts OFF (never on-but-waiting), and says once where to turn it on",
			changed && !human.SpareItems && (human.SellDuplicates == null) && !GamerFarm.Core.SpareLedger.Load("harness-human").Approved
			&& heard.Any(static h => h.Text.Contains("Spare items replaced Sell duplicate cards - turn it on in Settings to see what it would do", StringComparison.Ordinal)),
			string.Join(" | ", heard.Select(static h => h.Text)));
		Check("migration: a human-mode account that had packs off never starts opening them silently", human.OpenBoosterPacks == 0);
		var humanOff = new GamerFarm.Config.BotConfig { LegitMode = true };
		GamerFarm.Config.ConfigStore.MigrateSpare(humanOff, "harness-human2");
		Check("migration: Sell duplicate cards off - spare items stays off", !humanOff.SpareItems);
		var robot = new GamerFarm.Config.BotConfig { UnpackBoosterPacks = true };
		GamerFarm.Config.ConfigStore.MigrateSpare(robot, "harness-robot");
		Check("migration: Open booster packs on is 'always', as it was", robot.OpenBoosterPacks == 2 && robot.UnpackBoosterPacks);
		var robot2 = new GamerFarm.Config.BotConfig();
		GamerFarm.Config.ConfigStore.MigrateSpare(robot2, "harness-robot2");
		Check("migration: a robot that had packs off keeps them shut (never)", robot2.OpenBoosterPacks == 0);
		var chosen = System.Text.Json.JsonSerializer.Deserialize<GamerFarm.Config.BotConfig>("""{"SellDuplicates":true,"SpareItems":false,"OpenBoosterPacks":0,"UnpackBoosterPacks":true}""")!;
		GamerFarm.Config.ConfigStore.MigrateSpare(chosen, "harness-chosen");
		Check("migration: a choice already made in 1.8.0 is never overwritten by the old switches", !chosen.SpareItems && chosen.OpenBoosterPacks == 0);
		string written = System.Text.Json.JsonSerializer.Serialize(human);
		Check("migration 1.8.6: the old Sell duplicate cards switch is never written any more (no 1.7.x to roll back to); packs' mirror stays",
			!written.Contains("SellDuplicates", StringComparison.Ordinal) && written.Contains("\"UnpackBoosterPacks\":false", StringComparison.Ordinal), written);

		// ── commands
		var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
		var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
			.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
		var spareBot = new GamerFarm.Core.Bot("sparebot", new GamerFarm.Config.BotConfig { SpareItems = true });
		bots["sparebot"] = spareBot;
		Check("gems: the words in either order - and the old 'ok' is 'on'", Commands.GemsWords(mgr, ["ok", "sparebot"]) == ("on", "sparebot") && Commands.GemsWords(mgr, ["sparebot", "hold"]) == ("off", "sparebot") && Commands.GemsWords(mgr, ["sparebot", "do"]) == ("do", "sparebot")
			&& Commands.GemsWords(mgr, []) == ("preview", null));
		string notYet = await Commands.RunAsync(mgr, "gems do sparebot");
		Check("gems do: while it's off it refuses and says how to turn it on", notYet.Contains("'spare on sparebot' turns it on", StringComparison.Ordinal) && !GamerFarm.Core.SpareLedger.Load("sparebot").Approved, notYet);
		string ok = await Commands.RunAsync(mgr, "gems ok sparebot");
		Check("gems ok (the old word for on): lets the account act from then on, and says so", GamerFarm.Core.SpareLedger.Load("sparebot").Approved && spareBot.Cfg.SpareItems && ok.Contains("Spare items is on", StringComparison.Ordinal), ok);
		string offline = await Commands.RunAsync(mgr, "gems do sparebot");
		Check("gems do: after ok, a signed-out account says so instead of acting", offline.Contains("not logged in", StringComparison.Ordinal), offline);
		string all = await Commands.RunAsync(mgr, "gems ok all");
		Check("gems ok: one account at a time, never 'all'", all.Contains("one account at a time", StringComparison.Ordinal), all);
		string previewOff = await Commands.RunAsync(mgr, "gems preview sparebot");
		Check("gems preview: a signed-out account says so", previewOff.Contains("not logged in", StringComparison.Ordinal), previewOff);
		string boosterOff = await Commands.RunAsync(mgr, "booster open sparebot");
		Check("booster open: part of the booster command, and a signed-out account says so", boosterOff.Contains("not logged in", StringComparison.Ordinal), boosterOff);
		Check("Steam chat: 'gems ok' and 'gems do' are the owner's word, a preview isn't",
			Commands.SteamChatRefusesAnswer(mgr, "gems ok sparebot") && Commands.SteamChatRefusesAnswer(mgr, "gems sparebot do") && !Commands.SteamChatRefusesAnswer(mgr, "gems sparebot preview")
			&& Commands.SteamChatRefusesAnswer(mgr, "booster sparebot open do") && !Commands.SteamChatRefusesAnswer(mgr, "booster sparebot open"));

		// ── the human-mode gate: a human-mode account acts only in its own day; a robot any time
		var humanBot = new GamerFarm.Core.Bot("harness-spare-human", new GamerFarm.Config.BotConfig { LegitMode = true, SpareItems = true, QuietDelayMinMinutes = 0, QuietDelayMaxMinutes = 0 });
		typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(humanBot, GamerFarm.Core.BotState.Online);
		typeof(GamerFarm.Core.Bot).GetProperty("OnlineSince")!.SetValue(humanBot, DateTime.UtcNow.AddHours(-2));
		var robotBot = new GamerFarm.Core.Bot("harness-spare-robot", new GamerFarm.Config.BotConfig { SpareItems = true });
		Check("human gate: spare items waits for a human-mode account's day", !new GamerFarm.Modules.SpareItems(humanBot).DayAllows && new GamerFarm.Modules.SpareItems(robotBot).DayAllows);
		Check("human gate: so does opening packs", !new GamerFarm.Modules.PackOpener(humanBot).DayAllows && new GamerFarm.Modules.PackOpener(robotBot).DayAllows);
		await humanBot.DisposeAsync();
		await robotBot.DisposeAsync();
		await spareBot.DisposeAsync();
	} finally {
		GamerFarm.Log.Published -= onHeard;
		GamerFarm.Log.Suppressed = wasSuppressed;
		GamerFarm.Core.SparePrices.Reset();
		GamerFarm.Core.SpareLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);

		TestTemp.Gone(tmpRoot);   // tried again while a late write lets go (slow Macs)
	}
}

// ── 1.8.0: live stats (hours and cards totals on gamer.mom) - never the real network ──────────────────
internal static async Task Block221Async() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	string dRoot = Path.Combine(Path.GetTempPath(), "nf-livestats-" + Guid.NewGuid().ToString("N"));
	bool wasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	string? realPingUrl = Environment.GetEnvironmentVariable("GAMERFARM_PING_URL");
	MethodInfo ftReset = typeof(GamerFarm.Core.FarmTotals).GetMethod("Reset", BindingFlags.Static | BindingFlags.NonPublic)!;
	void FtFresh() => ftReset.Invoke(null, null);
	GamerFarm.Config.GlobalConfig liveWas = GamerFarm.Config.Live.Global;
	// These checks make a batch at every ping; the 6-hour spacing (1.8.0) has its own checks.
	FieldInfo ftGap = typeof(GamerFarm.Core.FarmTotals).GetField("_batchGap", BindingFlags.Static | BindingFlags.NonPublic)!;
	ftGap.SetValue(null, TimeSpan.Zero);
	// No history from before here: the one-time catch-up has checks of its own.
	FieldInfo ftPast = typeof(GamerFarm.Core.FarmTotals).GetField("PastTotals", BindingFlags.Static | BindingFlags.NonPublic)!;
	object? ftPastWas = ftPast.GetValue(null);
	ftPast.SetValue(null, new Func<(double, int, int, int)>(static () => (0, 0, 0, 0)));

	try {
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", null);
		GamerFarm.Config.ConfigStore.UseRoot(dRoot);
		FtFresh();
		string ftPath = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "farm-totals.json");
		DateTime ft0 = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
		GamerFarm.Config.GlobalConfig ftShare = new(), countOff = new() { CountMeAsUser = false }, shareOff = new() { ShareFarmTotals = false };

		Check("live stats: \"Share my hours and cards totals\" is on by default", ftShare.ShareFarmTotals && GamerFarm.Core.FarmTotals.Sharing(ftShare));
		Check("live stats: with \"Count me as a user\" off nothing is shared, whatever the ftShare switch says", !GamerFarm.Core.FarmTotals.Sharing(countOff) && countOff.ShareFarmTotals);
		GamerFarm.Config.SettingDef? shareDef = GamerFarm.Config.Settings.FindGlobal("ShareFarmTotals");
		Check("live stats: the setting is basic, in the Updates & plugins group with Count me as a user, shown only while that is on",
			shareDef is { Advanced: false, Section: "Updates & plugins", Kind: GamerFarm.Config.SettingKind.Bool, ShowWhen: "CountMeAsUser=true" } && shareDef.Tooltip.Contains("41.5 hours", StringComparison.Ordinal));
		Check("live stats: Count me as a user's description now mentions the totals", GamerFarm.Config.Settings.FindGlobal("CountMeAsUser")!.Tooltip.Contains("hours and cards totals", StringComparison.Ordinal));

		// Off: nothing counted, nothing kept.
		GamerFarm.Core.FarmTotals.NotePlay(countOff, 30, 3, ft0);
		GamerFarm.Core.FarmTotals.NoteCard(shareOff, ft0);
		Check("live stats: off counts nothing (count off, or ftShare off)", GamerFarm.Core.FarmTotals.Unsent() is { FreshHours: 0, FreshCards: 0, Waiting: null }
			&& GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0.AddHours(1)) == null);

		// On: 30 minutes of 3 games is 1.5 game-hours, and 2 cards.
		FtFresh();
		GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0);   // starts the window at ft0
		GamerFarm.Core.FarmTotals.NotePlay(ftShare, 30, 3, ft0.AddMinutes(30));
		GamerFarm.Core.FarmTotals.NoteCard(ftShare, ft0.AddMinutes(40));
		GamerFarm.Core.FarmTotals.NoteCard(ftShare, ft0.AddMinutes(50));
		GamerFarm.Core.FarmTotals.Batch? b1 = GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0.AddHours(1));
		Check("live stats: a batch is game-hours and cards since the last one (3 games for 30 minutes = 1.5h, 2 cards)", b1 is { Hours: 1.5, Cards: 2 } && GamerFarm.Core.FarmTotals.IsBatchName(b1.B), $"{b1}");
		Check("live stats: the batch is on disk before it's sent", File.Exists(ftPath) && File.ReadAllText(ftPath).Contains(b1!.B, StringComparison.Ordinal));
		Check("live stats: what's on disk is only numbers and the batch name - no account, game or card",
			System.Text.Json.JsonDocument.Parse(File.ReadAllText(ftPath)).RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(["FreshMinutes", "FreshCards", "FreshSince", "Pending", "LiveSince", "Old",
				"FreshGems", "FreshBadges", "FreshPacks", "FreshSold"]));

		// Not taken (a failed ping, or gamer.mom without "got"): the SAME batch goes next time; new hours wait apart.
		GamerFarm.Core.FarmTotals.NotePlay(ftShare, 60, 1, ft0.AddMinutes(90));
		GamerFarm.Core.FarmTotals.Batch? again = GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0.AddHours(2));
		Check("live stats: a batch gamer.mom didn't take goes again unchanged - same name, same numbers", again == b1, $"{again} vs {b1}");
		Check("live stats: hours banked meanwhile wait apart, not added to the batch already sent", GamerFarm.Core.FarmTotals.Unsent() is { FreshHours: 1.0, FreshCards: 0 });

		// After a restart the waiting batch is still the same one.
		FtFresh();
		Check("live stats: after a restart the waiting batch is still the same one (never resent under a new name)",
			GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0.AddHours(3)) == b1 && GamerFarm.Core.FarmTotals.Unsent().FreshHours == 1.0);

		GamerFarm.Core.FarmTotals.Acknowledged("0000000000000000", ft0.AddHours(3));
		Check("live stats: a \"got\" for another batch changes nothing", GamerFarm.Core.FarmTotals.Unsent().Waiting == b1);
		GamerFarm.Core.FarmTotals.Acknowledged(b1!.B, ft0.AddHours(3));
		GamerFarm.Core.FarmTotals.Batch? b2 = GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0.AddHours(3));
		Check("live stats: once taken, the next batch is only what came after", b2 is { Hours: 1.0, Cards: 0 } && (b2.B != b1.B), $"{b2}");
		GamerFarm.Core.FarmTotals.Acknowledged(b2!.B, ft0.AddHours(3));
		Check("live stats: nothing new - no batch at all (the ping is the plain four fields)", GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0.AddHours(4)) == null);

		// Under a tenth of an hour waits; never rounded up.
		GamerFarm.Core.FarmTotals.NotePlay(ftShare, 5, 1, ft0.AddHours(4.1));
		Check("live stats: under a tenth of an hour isn't sent yet - it carries over", GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0.AddHours(5)) == null
			&& Math.Abs(GamerFarm.Core.FarmTotals.Unsent().FreshHours - (5 / 60.0)) < 1e-9);
		GamerFarm.Core.FarmTotals.NotePlay(ftShare, 4, 1, ft0.AddHours(5.1));
		GamerFarm.Core.FarmTotals.Batch? b3 = GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0.AddHours(6));
		Check("live stats: 9 minutes is 0.1 hours sent, 3 minutes kept", b3 is { Hours: 0.1 } && Math.Abs(GamerFarm.Core.FarmTotals.Unsent().FreshHours - (3 / 60.0)) < 1e-9, $"{b3}");
		GamerFarm.Core.FarmTotals.Acknowledged(b3!.B, ft0.AddHours(6));

		// The cap: what 2 accounts could do in 10 minutes - 32 games each, a card per game every half hour.
		for (int i = 0; i < 400; i++) GamerFarm.Core.FarmTotals.NotePlay(ftShare, 5, 32, ft0.AddHours(6.1));
		for (int i = 0; i < 500; i++) GamerFarm.Core.FarmTotals.NoteCard(ftShare, ft0.AddHours(6.1));
		GamerFarm.Core.FarmTotals.Batch? capped = GamerFarm.Core.FarmTotals.ForPing(ftShare, 2, ft0.AddHours(6).AddMinutes(10));
		Check("live stats: capped to what's physically possible since the last batch (2 accounts × 32 games × 10 min = 10.6h, 21 cards)",
			capped is { Hours: 10.6, Cards: 21 }, $"{capped}");
		Check("live stats: what's over the cap is dropped, not carried into the next batch", GamerFarm.Core.FarmTotals.Unsent() is { FreshHours: 0, FreshCards: 0 });
		FtFresh();
		GamerFarm.Core.FarmTotals.ForPing(shareOff, 1, ft0);
		GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0);
		GamerFarm.Core.FarmTotals.NotePlay(ftShare, 1, 500, ft0.AddMinutes(30));
		Check("live stats: more than Steam's 32 games at once counts as 32", Math.Abs(GamerFarm.Core.FarmTotals.Unsent().FreshHours - (32 / 60.0)) < 1e-9);
		GamerFarm.Core.FarmTotals.ForPing(shareOff, 1, ft0);
		GamerFarm.Core.FarmTotals.ForPing(ftShare, 2, ft0.AddHours(6));
		for (int i = 0; i < 400; i++) GamerFarm.Core.FarmTotals.NotePlay(ftShare, 5, 32, ft0.AddHours(6.1));
		capped = GamerFarm.Core.FarmTotals.ForPing(ftShare, 2, ft0.AddHours(6).AddMinutes(10));

		// A batch nobody ever takes is dropped after a week; switching sharing off drops everything.
		Check("live stats: a batch never taken is still sent after 6 days", capped != null && GamerFarm.Core.FarmTotals.ForPing(ftShare, 2, ft0.AddDays(6)) == capped);
		Check("live stats: ...and dropped after 7", GamerFarm.Core.FarmTotals.ForPing(ftShare, 2, ft0.AddDays(7).AddHours(7)) == null && GamerFarm.Core.FarmTotals.Unsent().Waiting == null);
		GamerFarm.Core.FarmTotals.NotePlay(ftShare, 60, 2, ft0.AddDays(8));
		GamerFarm.Core.FarmTotals.ForPing(ftShare, 2, ft0.AddDays(8).AddHours(1));
		Check("live stats: sharing switched off drops what's waiting and what's fresh", GamerFarm.Core.FarmTotals.ForPing(shareOff, 2, ft0.AddDays(8).AddHours(2)) == null
			&& GamerFarm.Core.FarmTotals.Unsent() is { FreshHours: 0, FreshCards: 0, Waiting: null });

		// Can't save the batch: it isn't sent (it could go twice under two names after a restart).
		FtFresh();
		if (File.Exists(ftPath)) File.Delete(ftPath);
		Directory.CreateDirectory(ftPath);   // a folder where the file goes: every write fails
		GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0);
		GamerFarm.Core.FarmTotals.NotePlay(ftShare, 60, 1, ft0.AddMinutes(30));
		Check("live stats: a batch that can't be saved isn't sent, and its hours aren't lost", GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, ft0.AddHours(1)) == null
			&& GamerFarm.Core.FarmTotals.Unsent() is { FreshHours: 1.0, Waiting: null });
		Directory.Delete(ftPath);
		FtFresh();

		// Fed by the history: a playtime tick with real games, and a card drop.
		GamerFarm.Config.Live.Global = ftShare;
		GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, DateTime.UtcNow);   // counting has started: the tick that starts it goes in the one-time catch-up instead
		GamerFarm.Core.History.AddPlay("d-test", 2, [730, 440, 0]);
		GamerFarm.Core.History.Record(GamerFarm.Stats.KindCard, "d-test", DateTime.UtcNow);
		GamerFarm.Core.History.Record(GamerFarm.Stats.KindComment, "d-test", DateTime.UtcNow);
		Check("live stats: the history's playtime tick and card drops feed it (2 min × 2 real games, 1 card; comments don't count)",
			GamerFarm.Core.FarmTotals.Unsent() is { FreshCards: 1 } u && Math.Abs(u.FreshHours - (4 / 60.0)) < 1e-9, $"{GamerFarm.Core.FarmTotals.Unsent()}");
		GamerFarm.Config.Live.Global = liveWas;

		// The body: the four fields as before without a batch, h/c/b with one; well under the site's 512 bytes.
		GamerFarm.Core.FarmTotals.Batch big = new("0123456789abcdef", 32000.5, 64000, ft0);
		using (System.Text.Json.JsonDocument plain = System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(3, null)),
			withTotals = System.Text.Json.JsonDocument.Parse(GamerFarm.Core.UserCount.Body(1000, big))) {
			Check("live stats: no batch → the same four fields as before", plain.RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(["id", "v", "os", "a"]));
			Check("live stats: a batch adds h (hours), c (cards) and b (its name) - nothing else",
				withTotals.RootElement.EnumerateObject().Select(p => p.Name).SequenceEqual(["id", "v", "os", "a", "h", "c", "b"])
				&& (withTotals.RootElement.GetProperty("h").GetDouble() == 32000.5) && (withTotals.RootElement.GetProperty("c").GetInt32() == 64000)
				&& (withTotals.RootElement.GetProperty("b").GetString() == "0123456789abcdef"));
		}
		Check("live stats: the biggest body is well under gamer.mom's 512-byte limit (old and new site)", System.Text.Encoding.UTF8.GetByteCount(GamerFarm.Core.UserCount.Body(1000, big)) < 300);
		Check("live stats: \"got\" is read only from a 200, only a batch name", GamerFarm.Core.UserCount.ParseGot(System.Net.HttpStatusCode.OK, """{"users":1,"accounts":2,"got":"0123456789abcdef"}""") == "0123456789abcdef"
			&& GamerFarm.Core.UserCount.ParseGot(System.Net.HttpStatusCode.OK, """{"users":1,"accounts":2}""") == null
			&& GamerFarm.Core.UserCount.ParseGot(System.Net.HttpStatusCode.OK, """{"got":"zz"}""") == null
			&& GamerFarm.Core.UserCount.ParseGot(System.Net.HttpStatusCode.ServiceUnavailable, """{"got":"0123456789abcdef"}""") == null
			&& GamerFarm.Core.UserCount.ParseGot(System.Net.HttpStatusCode.OK, "nope") == null);

		// Through the ping, against an old gamer.mom (no "got"), a failing one, then the new one.
		FtFresh();
		GamerFarm.Core.FarmTotals.ForPing(ftShare, 1, DateTime.UtcNow.AddHours(-1));
		GamerFarm.Core.FarmTotals.NotePlay(ftShare, 60, 2, DateTime.UtcNow.AddMinutes(-30));
		FakePing oldSite = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"users":5,"accounts":9}""") }));
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(oldSite)) {
			await GamerFarm.Core.UserCount.PingAsync(http, ftShare);
		}
		string firstBody = oldSite.Body;
		string? sentB = System.Text.Json.JsonDocument.Parse(firstBody).RootElement.TryGetProperty("b", out var bEl) ? bEl.GetString() : null;
		Check("live stats: the ping carries the batch (2 hours)", sentB != null && firstBody.Contains("\"h\":2", StringComparison.Ordinal), firstBody);
		Check("live stats: an old gamer.mom (no \"got\") keeps the batch waiting - nothing lost", GamerFarm.Core.FarmTotals.Unsent().Waiting?.B == sentB);
		FakePing down = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable) { Content = new StringContent("""{"error":"unavailable"}""") }));
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(down)) {
			await GamerFarm.Core.UserCount.PingAsync(http, ftShare);
		}
		FakePing noAnswer = new((_, _) => throw new HttpRequestException("no route"));
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(noAnswer)) {
			await GamerFarm.Core.UserCount.PingAsync(http, ftShare);
		}
		Check("live stats: a failed ping sends the same batch again, never a second one", down.Body.Contains("\"b\":\"" + sentB + "\"", StringComparison.Ordinal)
			&& GamerFarm.Core.FarmTotals.Unsent().Waiting?.B == sentB);
		FakePing newSite = new(async (req, ct) => {
			string sent = await req.Content!.ReadAsStringAsync(ct);
			string b = System.Text.Json.JsonDocument.Parse(sent).RootElement.GetProperty("b").GetString()!;
			return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent($$"""{"users":5,"accounts":9,"got":"{{b}}"}""") };
		});
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(newSite)) {
			await GamerFarm.Core.UserCount.PingAsync(http, ftShare);
		}
		Check("live stats: the new gamer.mom's \"got\" ends it - the batch is done", newSite.Body.Contains("\"b\":\"" + sentB + "\"", StringComparison.Ordinal)
			&& GamerFarm.Core.FarmTotals.Unsent().Waiting == null);
		FakePing after = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""{"users":5,"accounts":9}""") }));
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(after)) {
			await GamerFarm.Core.UserCount.PingAsync(http, ftShare);
		}
		Check("live stats: after that, nothing new to send → the plain four fields", !after.Body.Contains("\"b\"", StringComparison.Ordinal) && after.Body.Contains("\"a\":", StringComparison.Ordinal));
		FakePing silentD = new((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)));
		using (HttpClient http = GamerFarm.Core.UserCount.MakeClient(silentD)) {
			await GamerFarm.Core.UserCount.PingAsync(http, countOff);
		}
		Check("live stats: Count me as a user off still sends nothing at all", silentD.Calls == 0);
	} finally {
		GamerFarm.Config.Live.Global = liveWas;
		GamerFarm.Core.UserCount.Forget();
		Environment.SetEnvironmentVariable("GAMERFARM_PING_URL", realPingUrl);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		ftReset.Invoke(null, null);
		ftGap.SetValue(null, GamerFarm.Core.FarmTotals.BatchEvery);
		ftPast.SetValue(null, ftPastWas);
		GamerFarm.Log.Suppressed = wasSuppressed;
		TestTemp.Gone(dRoot);
	}
}

// ── 1.8.0: sale events - Steam Awards and Next Fest, from saved pages; never the real network ─────────────
internal static async Task Block222Async() {
	string saleDir = Path.Combine(AppContext.BaseDirectory, "samples", "sale-events");
	string Sample(string name) => File.ReadAllText(Path.Combine(saleDir, name));
	string nomPage = Sample("steamawards-nominations.html"), votePage = Sample("steamawards-voting.html"), overPage = Sample("steamawards-over.html"),
		nonePage = Sample("steamawards-none.html"), festPage = Sample("nextfest.html");
	DateTime nomNow = new(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);      // nominations week
	DateTime voteNow = new(2025, 12, 22, 18, 0, 0, DateTimeKind.Utc);     // winter sale
	DateTime octNow = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);      // nothing on (bar Next Fest next week)

	bool saleRealIds = Directory.GetFiles(saleDir).Any(file =>
		System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"7656\d{13}").Any(id => ulong.Parse(id.Value) >= 76561197960265728));
	Check("sale events: the saved samples carry no real Steam ids", !saleRealIds);

	// The pages.
	GamerFarm.Modules.SaleEventPages.Awards? nom = GamerFarm.Modules.SaleEventPages.ParseAwards(nomPage);
	GamerFarm.Modules.SaleEventPages.Awards? vote = GamerFarm.Modules.SaleEventPages.ParseAwards(votePage);
	GamerFarm.Modules.SaleEventPages.Awards? over = GamerFarm.Modules.SaleEventPages.ParseAwards(overPage);
	Check("sale events: the nominations page's config is read - 11 categories (130-140), badge tasks, nothing voted",
		nom is { Categories.Count: 11, Votes.Count: 0, Quests.Count: 4 } && nom.Categories[0].Id == 130 && nom.Categories[^1].Id == 140 && nom.Quests.Count(q => q) == 1);
	Check("sale events: the voting page's config is read - finalists, this account's 2 votes, the sale's app id",
		vote is { Categories.Count: 11, Votes.Count: 2, SaleAppId: 4147080 } && vote.Categories[0].Finalists.Count == 5 && vote.Votes[131] == 730);
	Check("sale events: a page without the awards config (signed out, not running) reads as nothing", GamerFarm.Modules.SaleEventPages.ParseAwards(nonePage) == null
		&& GamerFarm.Modules.SaleEventPages.ParseAwards(null) == null && GamerFarm.Modules.SaleEventPages.ParseAwards("<div data-steam_awards_config=\"not json\"></div>") == null);
	string modernPage = Sample("steamawards-nominations-2026.html");
	GamerFarm.Modules.SaleEventPages.Awards? modern = GamerFarm.Modules.SaleEventPages.ParseAwards(modernPage);
	Check("sale events: the 2026 page's React Query cache is read - categories, sale app id, badge tasks - and its nominations aren't taken for votes",
		modern is { Categories.Count: 3, Votes.Count: 0, VotesKnown: false, SaleAppId: 5350740, Quests.Count: 4 } && modern.Categories[0].Id == 150
		&& modern.Quests.Count(static q => q) == 1,
		$"{modern?.Categories.Count} categories, {modern?.Votes.Count} votes, sale {modern?.SaleAppId}, {modern?.Quests.Count} quests");
	Check("sale events: nominations are open on the 2026 page too (voting starts 17 December)",
		GamerFarm.Modules.SaleEventPages.NominationsOpen(modern, nomNow) && !GamerFarm.Modules.SaleEventPages.VotingOpen(modern, nomNow));
	// The real nominations page as Steam served it on 25 November 2026, signed out: all 14 categories, voting from 17 December.
	GamerFarm.Modules.SaleEventPages.Awards? live = GamerFarm.Modules.SaleEventPages.ParseAwards(Sample("steamawards-nominations-2026-live.html"));
	Check("sale events: Steam's real 2026 nominations page reads - 14 categories, the sale's app id, nominations open",
		live is { Categories.Count: 14, Votes.Count: 0, SaleAppId: 5350740 } && live.Categories[0].Id == 150
		&& GamerFarm.Modules.SaleEventPages.NominationsOpen(live, nomNow) && !GamerFarm.Modules.SaleEventPages.VotingOpen(live, nomNow),
		$"{live?.Categories.Count} categories, {live?.Votes.Count} votes, sale {live?.SaleAppId}");
	Check("sale events: an ssr-data script without award state reads as nothing",
		GamerFarm.Modules.SaleEventPages.ParseAwards("<script id=\"valve-ssr-data\">{}</script>") == null);
	Check("sale events: nominations are open in late November, before voting starts", GamerFarm.Modules.SaleEventPages.NominationsOpen(nom, nomNow)
		&& !GamerFarm.Modules.SaleEventPages.VotingOpen(nom, nomNow));
	Check("sale events: nominations aren't open months ahead, or once voting has started", !GamerFarm.Modules.SaleEventPages.NominationsOpen(nom, octNow.AddMonths(-3))
		&& !GamerFarm.Modules.SaleEventPages.NominationsOpen(nom, new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc)));
	Check("sale events: voting is open during the winter sale (Steam's own start/end test)", GamerFarm.Modules.SaleEventPages.VotingOpen(vote, voteNow)
		&& !GamerFarm.Modules.SaleEventPages.NominationsOpen(vote, voteNow));
	Check("sale events: last year's awards (over) are neither open for votes nor nominations", !GamerFarm.Modules.SaleEventPages.VotingOpen(over, octNow)
		&& !GamerFarm.Modules.SaleEventPages.NominationsOpen(over, octNow) && !GamerFarm.Modules.SaleEventPages.VotingOpen(vote, new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc)));
	(DateTime Start, DateTime End)? fest = GamerFarm.Modules.SaleEventPages.ParseEventWindow(festPage);
	Check("sale events: Next Fest's dates come from its page (12-19 Oct 2026)", fest is { } fw && fw.Start == new DateTime(2026, 10, 12, 17, 0, 0, DateTimeKind.Utc)
		&& fw.End == new DateTime(2026, 10, 19, 17, 0, 0, DateTimeKind.Utc) && GamerFarm.Modules.SaleEventPages.ParseEventWindow(nonePage) == null);
	Check("sale events: Steam's answers - nominations (a skipped category is answered, as the skip placeholder), votes, played games",
		GamerFarm.Modules.SaleEventPages.ParseNominations(Sample("GetUserNominations-two.json")) is { Count: 2 } two && two[130] == 1245620
		&& two[131] == GamerFarm.Modules.SaleEventPages.SkipApp
		&& GamerFarm.Modules.SaleEventPages.ParseNominations(Sample("GetUserNominations-empty.json")) is { Count: 0 }
		&& GamerFarm.Modules.SaleEventPages.ParseNominations("<html>") == null
		&& GamerFarm.Modules.SaleEventPages.ParseVotes(Sample("SetVote.json")) is { Count: 3 } v3 && v3[132] == 1145360
		&& GamerFarm.Modules.SaleEventPages.ParsePlayed(Sample("GetNominationRecommendations.json")).Select(p => p.App).SequenceEqual([1245620u, 367520u, 105600u]));

	// Picking: only games it played - never Steam's suggestions, never the skip placeholder.
	var playedList = GamerFarm.Modules.SaleEventPages.ParsePlayed(Sample("GetNominationRecommendations.json"));
	Random pickRng = new(7);
	Check("sale events: \"most played\" nominates the most played fitting game", GamerFarm.Modules.SaleEventPages.PickNominee(playedList, 0, new HashSet<uint>(), pickRng) == 367520);
	Check("sale events: it tries not to nominate the same game twice", GamerFarm.Modules.SaleEventPages.PickNominee(playedList, 0, new HashSet<uint> { 367520 }, pickRng) == 1245620);
	HashSet<uint> anyPicks = [.. Enumerable.Range(0, 200).Select(_ => GamerFarm.Modules.SaleEventPages.PickNominee(playedList, 1, new HashSet<uint>(), pickRng)!.Value)];
	Check("sale events: \"any game it played\" picks among the played games only (not suggestions, not the placeholder)", anyPicks.SetEquals([1245620u, 367520u, 105600u]), string.Join(",", anyPicks));
	Check("sale events: nothing played that fits → no nominee", GamerFarm.Modules.SaleEventPages.PickNominee(GamerFarm.Modules.SaleEventPages.ParsePlayed(Sample("GetNominationRecommendations-none.json")), 0, new HashSet<uint>(), pickRng) == null);
	Check("sale events: votes for the finalist it played most", GamerFarm.Modules.SaleEventPages.PickVote([570, 730, 440], a => a == 440 ? 600 : a == 730 ? 30 : 0, pickRng) == 440);
	HashSet<uint> randomVotes = [.. Enumerable.Range(0, 200).Select(_ => GamerFarm.Modules.SaleEventPages.PickVote([570, 730, 440], _ => 0, pickRng)!.Value)];
	Check("sale events: played none of them → a finalist at random (always a finalist)", randomVotes.SetEquals([570u, 730u, 440u]));

	// The engine, against a fake Steam.
	GamerFarm.Config.BotConfig robot = new();
	FakeSaleWeb Web(string nomHtml, string voteHtml, string festHtml, string? userNoms = null, string? recs = null) => new() {
		Pages = { ["/steamawards/nominations"] = nomHtml, ["/steamawards"] = voteHtml, ["/sale/nextfest"] = festHtml },
		UserNominations = userNoms ?? Sample("GetUserNominations-empty.json"),
		Recommendations = recs ?? Sample("GetNominationRecommendations.json")
	};
	async Task<(FakeSaleWeb Web, GamerFarm.Modules.SaleEventsEngine Engine)> Look(FakeSaleWeb web, GamerFarm.Config.BotConfig cfg, DateTime now) {
		GamerFarm.Modules.SaleEventsEngine e = new(web, () => cfg, _ => 0, new Random(1));
		await e.LookAsync(now, CancellationToken.None);
		return (web, e);
	}
	Task<List<GamerFarm.Core.Said>> Steps(GamerFarm.Modules.SaleEventsEngine e) =>
		GamerFarm.Modules.SaleEvents.DoStepsAsync(e, false, (0, 0), (_, _) => Task.CompletedTask, () => true, CancellationToken.None);

	var (modernWeb, modernEngine) = await Look(Web(modernPage, overPage, festPage), robot, nomNow);
	List<GamerFarm.Core.Said> modernDid = await Steps(modernEngine);
	Check("sale events: with the 2026 page the robot nominates in every category the page lists",
		(modernWeb.Nominates.Count == 3) && (modernDid.Count == 3) && !modernEngine.AnythingLeft, $"{modernWeb.Nominates.Count} nominations");

	var (offWeb, offEngine) = await Look(Web(overPage, overPage, festPage), robot, octNow);
	List<GamerFarm.Core.Said> offDid = await Steps(offEngine);
	Check("sale events: outside an event it does nothing - no nomination, no vote, no Steam API call that changes anything",
		!offEngine.AnythingLeft && (offDid.Count == 0) && (offWeb.Nominates.Count == 0) && (offWeb.Votes.Count == 0) && !offWeb.Asked.Any(a => a.StartsWith("GET", StringComparison.Ordinal) || a.StartsWith("POST", StringComparison.Ordinal)));
	Check("sale events: outside Next Fest's dates Next Fest isn't on", !offEngine.NextFestOn);

	var (nomWeb, nomEngine) = await Look(Web(nomPage, overPage, festPage, Sample("GetUserNominations-two.json")), robot, nomNow);
	List<TimeSpan> robotWaits = [];
	List<GamerFarm.Core.Said> nomDid = await GamerFarm.Modules.SaleEvents.DoStepsAsync(nomEngine, false, GamerFarm.Modules.SaleEvents.Gap(robot, false),
		(w, _) => { robotWaits.Add(w); return Task.CompletedTask; }, () => true, CancellationToken.None);
	Check("sale events: a robot nominates in every category left straight away (9 - 130 was nominated and 131 skipped on Steam)", (nomWeb.Nominates.Count == 9) && (nomDid.Count == 9)
		&& !nomWeb.Nominates.Any(n => n.Category is 130 or 131) && !nomEngine.AnythingLeft, $"{nomWeb.Nominates.Count}");
	Check("sale events: ...a few seconds apart (5-20 s by default), not all at once", (robotWaits.Count == 8) && robotWaits.All(w => w >= TimeSpan.FromSeconds(5) && w <= TimeSpan.FromSeconds(20)));
	Check("sale events: every nomination is a game the account played, sent as \"from the games you played\" (source 6)",
		nomWeb.Nominates.All(n => (n.App is 1245620 or 367520 or 105600) && (n.Source == 6)));
	Check("sale events: the first goes to the most played game it hadn't used yet", nomWeb.Nominates[0].App == 367520);

	var (oneWeb, oneEngine) = await Look(Web(nomPage, overPage, festPage), robot, nomNow);
	List<GamerFarm.Core.Said> humanDid = await GamerFarm.Modules.SaleEvents.DoStepsAsync(oneEngine, true, GamerFarm.Modules.SaleEvents.Gap(robot, true),
		(_, _) => throw new InvalidOperationException("a human-mode step never waits in-line"), () => true, CancellationToken.None);
	Check("sale events: a human-mode account does one step at a time (the gate spaces the next)", (humanDid.Count == 1) && (oneWeb.Nominates.Count == 1) && oneEngine.AnythingLeft);
	var (stopWeb, stopEngine) = await Look(Web(nomPage, overPage, festPage), robot, nomNow);
	await GamerFarm.Modules.SaleEvents.DoStepsAsync(stopEngine, false, (0, 0), (_, _) => Task.CompletedTask, () => false, CancellationToken.None);
	Check("sale events: signed out or paused - it stops at once", stopWeb.Nominates.Count == 0);

	var (emptyWeb, emptyEngine) = await Look(Web(nomPage, overPage, festPage, recs: Sample("GetNominationRecommendations-none.json")), robot, nomNow);
	List<GamerFarm.Core.Said> emptyDid = await Steps(emptyEngine);
	Check("sale events: no played game fits → each category is skipped the way the page's Skip button does (2.0.5), never a game it didn't play",
		(emptyWeb.Nominates.Count == 11) && emptyWeb.Nominates.All(n => (n.App == GamerFarm.Modules.SaleEventPages.SkipApp) && (n.Source == 0))
		&& !emptyEngine.AnythingLeft && (emptyEngine.Skipped == 11) && (emptyEngine.Nominated?.Count == 11)
		&& emptyDid.All(d => d.ToEnglish().StartsWith("skipped the Steam Awards category ", StringComparison.Ordinal)),
		$"{emptyWeb.Nominates.Count} sent, {emptyEngine.Skipped} skipped; {string.Join(" | ", emptyDid.Select(d => d.ToEnglish()))}");

	var (refusedWeb, refusedEngine) = await Look(Web(nomPage, overPage, festPage), robot, nomNow);
	refusedWeb.RefuseNominations = true;
	List<GamerFarm.Core.Said> refusedDid = await Steps(refusedEngine);
	List<GamerFarm.Core.Said> refusedFails = refusedEngine.TakeFailures();
	Check("sale events: Steam refusing (a limited account) - each category tried once, not hammered, and said",
		(refusedWeb.Nominates.Count == 11) && (refusedWeb.Nominates.Select(n => n.Category).Distinct().Count() == 11) && !refusedEngine.AnythingLeft && (refusedEngine.Refusal != null));
	Check("sale events: a nomination Steam didn't take is a failure for the log, never a \"nominated\" line (2.0.5)",
		(refusedDid.Count == 0) && (refusedFails.Count == 11) && (refusedEngine.Nominated?.Count == 0)
		&& refusedFails.All(f => f.ToEnglish().StartsWith("Steam didn't take the nomination of ", StringComparison.Ordinal) && f.ToEnglish().Contains(" - it tries again at the next look", StringComparison.Ordinal))
		&& (refusedEngine.TakeFailures().Count == 0),
		string.Join(" | ", refusedFails.Take(2).Select(f => f.ToEnglish())));

	// 2.0.5: the real 2026 page with Steam's real answers for two robot accounts on 25 November (game ids only, no account
	// ids): each category gets its own list of the games played that fit it, Hall of Fame and Labor of Love their older
	// games, VR none. With an empty category left empty, the count stuck at 13 and 8 of 14 and was retried every look in silence.
	string livePage = Sample("steamawards-nominations-2026-live.html");
	string Played(params (uint App, int Minutes)[] apps) => apps.Length == 0 ? """{"response":{}}"""
		: System.Text.Json.JsonSerializer.Serialize(new { response = new { played_app = apps.Select(a => new { appid = a.App, playtime = a.Minutes }) } });
	(uint, int)[] oldRecent = [(3280350, 432), (2868840, 55), (2483190, 31), (3764200, 18), (3357650, 13), (1962700, 7)];
	FakeSaleWeb oldWeb = Web(livePage, overPage, festPage);
	foreach ((int c, string? r) in new (int, string?)[] {
		(150, Played((1245620, 218282))), (151, Played(oldRecent)), (152, Played()), (153, Played((252490, 380165), (440, 272933), (108600, 174661), (570, 30))),
		(154, Played(oldRecent)), (155, Played(oldRecent)), (156, Played(oldRecent)), (157, Played(oldRecent)),
		(158, Played((2868840, 55), (2483190, 31), (3357650, 13), (1962700, 7))), (159, Played((3764200, 18))), (160, Played((2868840, 55), (3357650, 13))),
		(161, Played((3280350, 432))), (162, Played((3764200, 18), (3357650, 13))), (163, Played((1962700, 7))) }) {
		oldWeb.RecommendationsByCategory[c] = r;
	}
	var (_, oldEngine) = await Look(oldWeb, robot, nomNow);
	await Steps(oldEngine);
	Dictionary<uint, int> oldUses = oldWeb.Nominates.Where(n => n.App != GamerFarm.Modules.SaleEventPages.SkipApp).GroupBy(n => n.App).ToDictionary(g => g.Key, g => g.Count());
	Check("sale events: real 2026 answers (old) - all 14 categories answered: 13 games it played, VR skipped, none left to do",
		(oldWeb.Nominates.Count == 14) && (oldEngine.Nominated?.Count == 14) && (oldEngine.Skipped == 1) && !oldEngine.AnythingLeft
		&& oldWeb.Nominates.Single(n => n.Category == 152) is { App: GamerFarm.Modules.SaleEventPages.SkipApp, Source: 0 } && (oldEngine.TakeFailures().Count == 0),
		$"{oldWeb.Nominates.Count} sent, {oldEngine.Nominated?.Count} done, {oldEngine.Skipped} skipped");
	Check("sale events: ...a game goes in another category only when every other one that fits is used as often - no game three times (2.0.4 put one in 3)",
		(oldUses.Values.Max() == 2) && (oldWeb.Nominates.Single(n => n.Category == 162).App == 3357650) && (oldWeb.Nominates.Single(n => n.Category == 158).App == 1962700),
		string.Join(",", oldWeb.Nominates.Select(n => $"{n.Category}:{n.App}")));
	Check("sale events: ...each nomination is a game Steam listed as played for that very category",
		oldWeb.Nominates.Where(n => n.Source == 6).All(n => GamerFarm.Modules.SaleEventPages.ParsePlayed(oldWeb.RecommendationsByCategory[n.Category]).Any(p => p.App == n.App)));

	FakeSaleWeb kylroWeb = Web(livePage, overPage, festPage, recs: Played());
	foreach (int c in new[] { 151, 154, 155, 156, 157, 163 }) {
		kylroWeb.RecommendationsByCategory[c] = Played((4678800, 387));
	}
	kylroWeb.RecommendationsByCategory[150] = Played((578080, 255419));
	kylroWeb.RecommendationsByCategory[153] = Played((440, 249736), (304930, 54026), (570, 35158));
	var (_, kylroEngine) = await Look(kylroWeb, robot, nomNow);
	await Steps(kylroEngine);
	Check("sale events: real 2026 answers (kylro, one game from this year) - 8 nominated, the 6 with nothing played skipped, 14 of 14 answered",
		(kylroEngine.Nominated?.Count == 14) && (kylroEngine.Skipped == 6) && !kylroEngine.AnythingLeft
		&& (kylroWeb.Nominates.Count(n => n.App == 4678800) == 6) && kylroWeb.Nominates.Where(n => n.Category is 152 or (>= 158 and <= 162)).All(n => n.App == GamerFarm.Modules.SaleEventPages.SkipApp),
		$"{kylroEngine.Nominated?.Count} done, {kylroEngine.Skipped} skipped");

	// A skip already on Steam (made on the page) is an answered category - not asked again.
	var (_, skipEngine) = await Look(Web(nomPage, overPage, festPage, Sample("GetUserNominations-two.json")), robot, nomNow);
	Check("sale events: a category skipped on Steam's page counts as done, isn't nominated again, and isn't a game in use",
		!skipEngine.NominationsLeft().Contains(131) && !skipEngine.NominationsLeft().Contains(130) && (skipEngine.NominationsLeft().Count() == 9) && (skipEngine.Skipped == 1));

	// Steam took the call but kept the category's old game: a failure, not "nominated".
	var (keptWeb, keptEngine) = await Look(Web(nomPage, overPage, festPage), robot, nomNow);
	keptWeb.KeepOldNomination = true;
	List<GamerFarm.Core.Said> keptDid = await GamerFarm.Modules.SaleEvents.DoStepsAsync(keptEngine, true, (0, 0), (_, _) => Task.CompletedTask, () => true, CancellationToken.None);
	Check("sale events: Steam's answer still showing another game in the category - logged as not taken, the step counted",
		(keptDid.Count == 0) && (keptEngine.TakeFailures().Count == 1) && keptEngine.LastStepSent && (keptWeb.Nominates.Count == 1));

	// Steam not answering the read of a category: it isn't skipped (that would be a guess), and on a human-mode account
	// it doesn't use up the whole step - the next category is nominated in the same turn.
	FakeSaleWeb blankWeb = Web(nomPage, overPage, festPage);
	blankWeb.RecommendationsByCategory[130] = null;
	var (_, blankEngine) = await Look(blankWeb, robot, nomNow);
	List<GamerFarm.Core.Said> blankDid = await GamerFarm.Modules.SaleEvents.DoStepsAsync(blankEngine, true, (0, 0),
		(_, _) => throw new InvalidOperationException("a human-mode step never waits in-line"), () => true, CancellationToken.None);
	Check("sale events: a category whose read failed is neither skipped nor nominated; a human-mode step goes on to the next one",
		(blankDid.Count == 1) && (blankWeb.Nominates.Count == 1) && (blankWeb.Nominates[0].Category == 131) && !blankWeb.Nominates.Any(n => n.Category == 130)
		&& blankEngine.AnythingLeft && !blankEngine.NominationsLeft().Contains(130));
	var (_, blankAgain) = await Look(blankWeb, robot, nomNow);
	Check("sale events: ...and it's asked again at the next look", blankAgain.NominationsLeft().Contains(130));

	Check("sale events: picking by uses - the least used fitting game, most played among those",
		GamerFarm.Modules.SaleEventPages.PickNominee([(3764200u, 18), (3357650u, 13)], 0, new Dictionary<uint, int> { [3764200] = 2, [3357650] = 1 }, pickRng) == 3357650
		&& GamerFarm.Modules.SaleEventPages.PickNominee([(3764200u, 18)], 0, new Dictionary<uint, int> { [3764200] = 2 }, pickRng) == 3764200
		&& GamerFarm.Modules.SaleEventPages.PickNominee([], 0, new Dictionary<uint, int>(), pickRng) == null);
	Check("sale events: the 2026 page's category names are read (Hall of Fame first)", live!.Categories[0].Name == "Hall of Fame" && live.Categories.All(c => c.Name.Length > 0));

	var (voteWeb, voteEngine) = await Look(Web(overPage, votePage, festPage), robot, voteNow);
	await Steps(voteEngine);
	Check("sale events: a robot votes in each category not voted yet (9 of 11), for a finalist, in this sale", (voteWeb.Votes.Count == 9)
		&& !voteWeb.Votes.Any(v => v.VoteId is 130 or 131) && voteWeb.Votes.All(v => v.SaleApp == 4147080)
		&& voteWeb.Votes.All(v => vote!.Categories.First(c => c.Id == v.VoteId).Finalists.Contains(v.App)) && (voteEngine.Voted.Count == 11));
	Check("sale events: votes are POSTed to IStoreSalesService/SetVote; nominations go to ISteamAwardsService/Nominate", voteWeb.Asked.Contains("POST IStoreSalesService/SetVote")
		&& nomWeb.Asked.Contains("GET ISteamAwardsService/Nominate"));

	GamerFarm.Config.BotConfig noKinds = new() { SaleAwardsNominate = false, SaleAwardsVote = false, SaleNextFest = false };
	var (noKindsWeb, noKindsEngine) = await Look(Web(nomPage, votePage, festPage), noKinds, nomNow);
	Check("sale events: kinds switched off aren't even looked at, and nothing is done", (noKindsWeb.Asked.Count == 0) && !noKindsEngine.AnythingLeft);
	GamerFarm.Config.BotConfig votesOnly = new() { SaleAwardsNominate = false };
	var (votesOnlyWeb, votesOnlyEngine) = await Look(Web(nomPage, votePage, festPage), votesOnly, voteNow);
	await Steps(votesOnlyEngine);
	Check("sale events: nominations off - no nominations even while they're open", (votesOnlyWeb.Nominates.Count == 0) && (votesOnlyWeb.Votes.Count == 9));
	string noSalePage = votePage.Replace("&quot;appid&quot;: 4147080", "&quot;appid&quot;: 0", StringComparison.Ordinal);
	var (noSaleWeb, noSaleEngine) = await Look(Web(overPage, noSalePage, festPage), robot, voteNow);
	Check("sale events: no sale app id on the page → no votes (it can't tell which sale they're for)", (noSalePage != votePage) && !noSaleEngine.AnythingLeft && (noSaleEngine.Voting?.SaleAppId == 0));

	var (festWeb, festEngine) = await Look(Web(overPage, overPage, festPage), robot, new DateTime(2026, 10, 14, 0, 0, 0, DateTimeKind.Utc));
	Check("sale events: during Next Fest's dates it's on", festEngine.NextFestOn);

	// Who takes part, and the gaps.
	GamerFarm.Config.BotConfig human = new() { LegitMode = true };
	Check("sale events: on by default, every kind on, human-mode accounts on by default too", robot is { SaleEvents: true, SaleAwardsNominate: true, SaleAwardsVote: true, SaleQuests: true, SaleNextFest: true, SaleEventsHumanToo: true });
	Check("sale events: a robot takes part; a human-mode account unless switched off; nobody with the master switch off",
		GamerFarm.Modules.SaleEvents.Allowed(robot) && GamerFarm.Modules.SaleEvents.Allowed(human) && !GamerFarm.Modules.SaleEvents.Allowed(new GamerFarm.Config.BotConfig { LegitMode = true, SaleEventsHumanToo = false })
		&& GamerFarm.Modules.SaleEvents.Allowed(new GamerFarm.Config.BotConfig { LegitMode = true, SaleEventsHumanToo = true })
		&& !GamerFarm.Modules.SaleEvents.Allowed(new GamerFarm.Config.BotConfig { SaleEvents = false })
		&& !GamerFarm.Modules.SaleEvents.Allowed(new GamerFarm.Config.BotConfig { SaleEvents = false, LegitMode = true, SaleEventsHumanToo = true }));
	Check("sale events: gaps - seconds on a robot (5-20), minutes on a human-mode account (5-30), a backwards range is fixed",
		GamerFarm.Modules.SaleEvents.Gap(robot, false) == (5, 20) && GamerFarm.Modules.SaleEvents.Gap(human, true) == (5, 30)
		&& GamerFarm.Modules.SaleEvents.Gap(new GamerFarm.Config.BotConfig { SaleGapMinSeconds = 30, SaleGapMaxSeconds = 10 }, false) == (30, 30));

	// The settings: their own group, master switch and the most-needed switches basic, numbers advanced, human ones only in human mode.
	string[] saleNames = ["SaleEvents", "SaleEventsHumanToo", "SaleAwardsNominate", "SaleAwardsVote", "ClaimEventItems", "DiscoveryQueue", "SaleQuests", "SaleNextFest",
		"SaleNominatePick", "SaleGapMinSeconds", "SaleGapMaxSeconds", "SaleHumanGapMinMinutes", "SaleHumanGapMaxMinutes", "SaleCheckHours", "ClaimReplayBadge"];
	List<GamerFarm.Config.SettingDef?> saleDefs = [.. saleNames.Select(GamerFarm.Config.Settings.FindBot)];
	Check("sale events: every setting is in the Sale events part of Free stuff, per account, with a description",
		saleDefs.All(d => d is { Section: "Free stuff", Part: "Sale events" } && d.Tooltip.Length > 40));
	Check("sale events: the master switch comes first in its part and is basic", GamerFarm.Config.Settings.Bot.First(d => d.Part == "Sale events").Name == "SaleEvents" && !saleDefs[0]!.Advanced);
	Check("sale events: one basic switch; what it takes part in, the numbers and the rarer kinds are advanced (1.8.2)", saleDefs.Skip(1).All(d => d!.Advanced) && !saleDefs[0]!.Advanced);
	Check("sale events: the human-mode switch and the human gaps only show in human mode", saleDefs[1]!.Mode == "legit" && saleDefs[11]!.Mode == "legit" && saleDefs[12]!.Mode == "legit");

	// The command.
	Check("sale events: the 'events [account]' command exists and means this account from its own chat", GamerFarm.Commands.All.Any(c => c.Name == "events" && c.Args == "[account|all]") && GamerFarm.Commands.DefaultsToThisBot("events"));
}

// ── Steam Replay: the year's badge claimed once, by opening it and seeing the badge ──────────────────────────────
internal static async Task Block223Async() {
	const string ReplayPage = "<html><head><title>Steam Replay</title></head><body>the Replay app</body></html>";
	const string LoginPage = "<html><head><title>Sign In</title></head><body><div id=\"login_form\">sign in</div></body></html>";
	const string LoginPageGerman = "<html><head><title>Anmelden</title></head><body><script>{\"route\":\"/login\"}</script></body></html>";
	const string NoReplay = "<html><head><title>Steam</title></head><body>The specified URL was not found</body></html>";
	const string ReviewOk = """{"response":{"stats":{"account_id":1,"year":2026,"privacy_state":3}}}""";
	const string ReviewEmpty = """{"response":{}}""";
	const string ShareOk = """{"response":{"images":[{"name":"share","url_path":"social_sharing/replay2026/share.png"}]}}""";
	const string ShareEmpty = """{"response":{"images":[]}}""";
	// The badges page as Steam writes it: the Replay badge's row title, then its details.
	const string BadgesWith2026 = "<html><body><div class=\"badge_row is_link\"><div class=\"badge_title\"> Steam Replay 2026 &nbsp;<span class=\"badge_view_details\">View details</span> </div><div class=\"badge_info_title\">Steam Replay 2026</div></div></body></html>";
	const string BadgesWith2025 = "<html><body><div class=\"badge_row is_link\"><div class=\"badge_title\"> Steam Replay 2025 &nbsp;</div></div></body></html>";
	const string PagePath = "/yearinreview/";
	const ulong RpSteamId = 76561190000000001UL;
	string BadgesPath = $"/profiles/{RpSteamId}/badges/?l=english";
	DateTime rpDec2026 = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc), rpNov2026 = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
	GamerFarm.Modules.ReplayConditions rpReady = new(Online: true, WebReady: true, Paused: false, GateOpen: true);
	string rpRoot = Path.Combine(TestTemp.Folder, "replay-" + Guid.NewGuid().ToString("N")[..8]);
	Directory.CreateDirectory(rpRoot);
	string RpLedger(string n) => Path.Combine(rpRoot, $"replay-{n}.json");
	GamerFarm.Modules.ReplayLedger RpLoad(string n) => GamerFarm.Modules.ReplayLedger.Load(RpLedger(n));
	GamerFarm.Modules.ReplayEngine RpEngine(FakeSaleWeb web, GamerFarm.Modules.ReplayLedger ledger, Func<GamerFarm.Config.BotConfig>? cfg = null) =>
		new(web, cfg ?? (() => new GamerFarm.Config.BotConfig()), () => RpSteamId, ledger);
	FakeSaleWeb RpWeb(string? badges = BadgesWith2026, string? review = ReviewOk, string? share = ShareOk) {
		FakeSaleWeb web = new() { YearInReview = review, ReplayShareImage = share, Pages = { [PagePath] = ReplayPage } };

		if (badges != null) {
			web.Pages[BadgesPath] = badges;
		}

		return web;
	}

	Check("replay: the latest is this year's from December, last year's before that",
		(GamerFarm.Modules.ReplayPages.YearFor(rpDec2026) == 2026) && (GamerFarm.Modules.ReplayPages.YearFor(rpNov2026) == 2025)
		&& (GamerFarm.Modules.ReplayPages.YearFor(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)) == 2025));
	Check("replay: the year's data is read only when Steam answers with its stats for that year",
		GamerFarm.Modules.ReplayPages.ReviewData(ReviewOk, 2026) && !GamerFarm.Modules.ReplayPages.ReviewData(ReviewOk, 2025)
		&& !GamerFarm.Modules.ReplayPages.ReviewData(ReviewEmpty, 2026)
		&& !GamerFarm.Modules.ReplayPages.ReviewData("""{"response":{"stats":{"year":2025}}}""", 2026)
		&& !GamerFarm.Modules.ReplayPages.ReviewData("<html>", 2026) && !GamerFarm.Modules.ReplayPages.ReviewData(null, 2026));
	Check("replay: a malformed stats year neither throws nor rules the year out - the badge page is the proof",
		GamerFarm.Modules.ReplayPages.ReviewData("""{"response":{"stats":{"year":99999999999999}}}""", 2026)
		&& GamerFarm.Modules.ReplayPages.ReviewData("""{"response":{"stats":{"year":"2026"}}}""", 2026));
	Check("replay: the share image is read only when Steam answers with an image",
		GamerFarm.Modules.ReplayPages.ShareImage(ShareOk) && !GamerFarm.Modules.ReplayPages.ShareImage(ShareEmpty)
		&& !GamerFarm.Modules.ReplayPages.ShareImage(ReviewEmpty) && !GamerFarm.Modules.ReplayPages.ShareImage(null));
	Check("replay: the badge is found on the badges page for that year only - not another year's, not the sign-in page",
		GamerFarm.Modules.ReplayPages.BadgeShown(BadgesWith2026, 2026) && !GamerFarm.Modules.ReplayPages.BadgeShown(BadgesWith2026, 2025)
		&& !GamerFarm.Modules.ReplayPages.BadgeShown(BadgesWith2025, 2026) && !GamerFarm.Modules.ReplayPages.BadgeShown(LoginPage, 2026)
		&& !GamerFarm.Modules.ReplayPages.BadgeShown(null, 2026));
	Check("replay: the sign-in page is found by its route even when its title isn't English - and a Replay page isn't one",
		GamerFarm.Modules.ReplayPages.IsLogin(LoginPageGerman) && GamerFarm.Modules.ReplayPages.IsLogin(LoginPage)
		&& !GamerFarm.Modules.ReplayPages.IsLogin(ReplayPage) && !GamerFarm.Modules.ReplayPages.IsLogin(NoReplay));

	// Opened, both APIs answered, and the badge shows: claimed once, then never asked again that year.
	FakeSaleWeb rpWeb1 = RpWeb();
	GamerFarm.Modules.ReplayLedger rpLedger1 = RpLoad("1");
	var rpEngine1 = RpEngine(rpWeb1, rpLedger1);
	GamerFarm.Modules.ReplayOutcome rpGot1 = await rpEngine1.LookAsync(rpDec2026, rpReady, CancellationToken.None);
	DateTime rpKept1 = rpEngine1.NextLook;
	GamerFarm.Modules.ReplayOutcome rpAgain1 = await rpEngine1.LookAsync(rpDec2026.AddHours(3), rpReady, CancellationToken.None);
	Check("replay: opening the year and seeing its badge claims it and marks the year done",
		(rpGot1 == GamerFarm.Modules.ReplayOutcome.Claimed) && (rpLedger1.Year == 2026)
		&& rpWeb1.Asked.SequenceEqual(["PAGE " + PagePath, "GET ISaleFeatureService/GetUserYearInReview",
			"GET ISaleFeatureService/GetUserYearInReviewShareImage", "COMMUNITY " + BadgesPath]), string.Join(",", rpWeb1.Asked));
	Check("replay: ...the calls are the page's, for this account and year, in English",
		rpWeb1.ApiCalls.All(c => c.Args.Contains($"steamid={RpSteamId}") && c.Args.Contains("year=2026"))
		&& rpWeb1.ApiCalls.Single(c => c.Method == "GetUserYearInReviewShareImage").Args.Contains("language=english"));
	Check("replay: ...and the same year is never asked for again", (rpAgain1 == GamerFarm.Modules.ReplayOutcome.Done) && (rpWeb1.Asked.Count == 4));
	Check("replay: the year is kept in the state file, so a restart doesn't ask again", RpLoad("1").Year == 2026);
	Check("replay: pacing - about a day after a page was read (20 to 28 hours), read right after the claim",
		(rpKept1 - rpDec2026 >= TimeSpan.FromHours(20)) && (rpKept1 - rpDec2026 <= TimeSpan.FromHours(28)));
	Check("replay: ...and the next look is kept too, so a restart keeps the day's pacing", RpLoad("1").NextLook == rpKept1);

	// A next look from a bad clock is clamped; a sane one is kept.
	DateTime rpSoon = DateTime.UtcNow.AddHours(10), rpFar = DateTime.UtcNow.AddDays(10);
	File.WriteAllText(RpLedger("15"), $"{{\"Year\":2025,\"At\":\"2025-12-20T12:00:00Z\",\"LastLook\":\"2026-12-16T12:00:00Z\",\"NextLook\":\"{rpSoon:O}\"}}");
	File.WriteAllText(RpLedger("16"), $"{{\"Year\":2025,\"At\":\"2025-12-20T12:00:00Z\",\"LastLook\":\"2026-12-16T12:00:00Z\",\"NextLook\":\"{rpFar:O}\"}}");
	Check("replay: a next look from a bad clock is ignored - a sane one is kept",
		(new GamerFarm.Modules.ReplayEngine(new FakeSaleWeb(), () => new GamerFarm.Config.BotConfig(), () => RpSteamId, RpLoad("15")).NextLook == rpSoon)
		&& (new GamerFarm.Modules.ReplayEngine(new FakeSaleWeb(), () => new GamerFarm.Config.BotConfig(), () => RpSteamId, RpLoad("16")).NextLook == DateTime.MinValue));

	// Steam has no data for the year: not out, and nothing further is asked.
	FakeSaleWeb rpWeb2 = RpWeb(review: ReviewEmpty);
	GamerFarm.Modules.ReplayLedger rpLedger2 = RpLoad("2");
	GamerFarm.Modules.ReplayOutcome rpNone2 = await RpEngine(rpWeb2, rpLedger2).LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: Steam having no data for the year is not out yet - no share image or badge read, nothing marked",
		(rpNone2 == GamerFarm.Modules.ReplayOutcome.NotOut) && (rpLedger2.Year == null)
		&& rpWeb2.Asked.SequenceEqual(["PAGE " + PagePath, "GET ISaleFeatureService/GetUserYearInReview"]), string.Join(",", rpWeb2.Asked));

	// Both APIs answered but no badge on the page: not done, and not hammered - the next look is a day away.
	FakeSaleWeb rpWeb3 = RpWeb(badges: BadgesWith2025);
	GamerFarm.Modules.ReplayLedger rpLedger3 = RpLoad("3");
	var rpEngine3 = RpEngine(rpWeb3, rpLedger3);
	GamerFarm.Modules.ReplayOutcome rpAbsent3 = await rpEngine3.LookAsync(rpDec2026, rpReady, CancellationToken.None);
	GamerFarm.Modules.ReplayOutcome rpRetry3 = await rpEngine3.LookAsync(rpDec2026.AddDays(1), rpReady, CancellationToken.None);
	Check("replay: the Replay answering but its badge not on the page - not marked done, and looked at again",
		(rpAbsent3 == GamerFarm.Modules.ReplayOutcome.NotEarned) && (rpRetry3 == GamerFarm.Modules.ReplayOutcome.NotEarned)
		&& (rpLedger3.Year == null) && (rpWeb3.Asked.Count == 8));
	Check("replay: ...a day later, not in a few minutes",
		(rpEngine3.NextLook - rpDec2026.AddDays(1) >= TimeSpan.FromHours(20)) && (rpEngine3.NextLook - rpDec2026.AddDays(1) <= TimeSpan.FromHours(28)));

	// The share image refused: a retryable failure, but the badge page is still read, since the badge is the proof.
	FakeSaleWeb rpWeb4 = RpWeb(share: ShareEmpty, badges: BadgesWith2025);
	GamerFarm.Modules.ReplayLedger rpLedger4 = RpLoad("4");
	GamerFarm.Modules.ReplayOutcome rpShare4 = await RpEngine(rpWeb4, rpLedger4).LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: a share image Steam refuses with no badge is a retryable failure - the year isn't marked",
		(rpShare4 == GamerFarm.Modules.ReplayOutcome.Failed) && (rpLedger4.Year == null)
		&& rpWeb4.Asked.Any(static a => a.StartsWith("COMMUNITY", StringComparison.Ordinal)));

	// The share image refused but the badge is already on the page: the badge is the proof, so it's claimed.
	FakeSaleWeb rpWeb4b = RpWeb(share: ShareEmpty, badges: BadgesWith2026);
	GamerFarm.Modules.ReplayLedger rpLedger4b = RpLoad("41");
	GamerFarm.Modules.ReplayOutcome rpShareBadge4b = await RpEngine(rpWeb4b, rpLedger4b).LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: a share image refused but the badge already shown is still a claim - the badge is the proof",
		(rpShareBadge4b == GamerFarm.Modules.ReplayOutcome.Claimed) && (rpLedger4b.Year == 2026)
		&& rpWeb4b.Asked.Any(static a => a.StartsWith("COMMUNITY", StringComparison.Ordinal)));

	// The sign-in page instead of the Replay: a session problem, no API asked.
	FakeSaleWeb rpWeb5 = new() { Pages = { [PagePath] = LoginPage } };
	GamerFarm.Modules.ReplayLedger rpLedger5 = RpLoad("5");
	GamerFarm.Modules.ReplayOutcome rpLogin5 = await RpEngine(rpWeb5, rpLedger5).LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: the sign-in page is a session problem - never marked done, no API asked",
		(rpLogin5 == GamerFarm.Modules.ReplayOutcome.SignIn) && (rpLedger5.Year == null)
		&& !rpWeb5.Asked.Any(static a => a.StartsWith("GET", StringComparison.Ordinal) || a.StartsWith("COMMUNITY", StringComparison.Ordinal)));

	// The badge page coming back as the sign-in page: also a session problem.
	FakeSaleWeb rpWeb6 = RpWeb(badges: LoginPage);
	GamerFarm.Modules.ReplayOutcome rpBadgeLogin6 = await RpEngine(rpWeb6, RpLoad("6")).LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: the badges page coming back as the sign-in page is a session problem", rpBadgeLogin6 == GamerFarm.Modules.ReplayOutcome.SignIn);

	// The page itself: a 404 is not out, a 500 is a failure.
	FakeSaleWeb rpWeb7 = new();
	GamerFarm.Modules.ReplayOutcome rp404_7 = await RpEngine(rpWeb7, RpLoad("7")).LookAsync(rpDec2026, rpReady, CancellationToken.None);
	FakeSaleWeb rpWeb7b = new() { PageStatuses = { [PagePath] = 500 } };
	GamerFarm.Modules.ReplayOutcome rp500_7b = await RpEngine(rpWeb7b, RpLoad("71")).LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: a 404 page is not out yet, a 500 is a failure", (rp404_7 == GamerFarm.Modules.ReplayOutcome.NotOut) && (rp500_7b == GamerFarm.Modules.ReplayOutcome.Failed));

	// Rollover: last year done, and the new Replay is what December asks for.
	FakeSaleWeb rpWeb8 = RpWeb();
	GamerFarm.Modules.ReplayLedger rpLedger8 = RpLoad("8");
	rpLedger8.Mark(2025, rpDec2026.AddYears(-1), rpDec2026.AddYears(-1).AddHours(24));
	var rpEngine8 = RpEngine(rpWeb8, rpLedger8);
	GamerFarm.Modules.ReplayOutcome rpBefore8 = await rpEngine8.LookAsync(rpNov2026, rpReady, CancellationToken.None);
	GamerFarm.Modules.ReplayOutcome rpAfter8 = await rpEngine8.LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: a new year is tried once the old one is done, and only from December",
		(rpBefore8 == GamerFarm.Modules.ReplayOutcome.Done) && (rpAfter8 == GamerFarm.Modules.ReplayOutcome.Claimed)
		&& (rpLedger8.Year == 2026) && (rpWeb8.Asked.Count == 4), string.Join(",", rpWeb8.Asked));

	// Switches off: no request at all.
	FakeSaleWeb rpWeb9 = RpWeb();
	var rpEngine9 = RpEngine(rpWeb9, RpLoad("9"), () => new GamerFarm.Config.BotConfig { ClaimReplayBadge = false });
	GamerFarm.Modules.ReplayOutcome rpOff9 = await rpEngine9.LookAsync(rpDec2026, rpReady, CancellationToken.None);
	FakeSaleWeb rpWeb9b = RpWeb();
	var rpEngine9b = RpEngine(rpWeb9b, RpLoad("91"), () => new GamerFarm.Config.BotConfig { SaleEvents = false });
	GamerFarm.Modules.ReplayOutcome rpOff9b = await rpEngine9b.LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: switched off - its own switch or Steam events - the page is never asked for",
		(rpOff9 == GamerFarm.Modules.ReplayOutcome.Off) && (rpOff9b == GamerFarm.Modules.ReplayOutcome.Off) && (rpWeb9.Asked.Count == 0) && (rpWeb9b.Asked.Count == 0));

	// The human-mode gate: shut waits, open claims - one run of the flow.
	FakeSaleWeb rpWeb10 = RpWeb();
	var rpEngine10 = RpEngine(rpWeb10, RpLoad("10"), () => new GamerFarm.Config.BotConfig { LegitMode = true });
	GamerFarm.Modules.ReplayOutcome rpShut10 = await rpEngine10.LookAsync(rpDec2026, rpReady with { GateOpen = false }, CancellationToken.None);
	GamerFarm.Modules.ReplayOutcome rpOpen10 = await rpEngine10.LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: a shut human-mode gate waits with no request, and an open one claims",
		(rpShut10 == GamerFarm.Modules.ReplayOutcome.Waiting) && (rpOpen10 == GamerFarm.Modules.ReplayOutcome.Claimed) && (rpWeb10.Asked.Count == 4));

	// Paused, signed out, web session not ready: no request.
	FakeSaleWeb rpWeb11 = RpWeb();
	var rpEngine11 = RpEngine(rpWeb11, RpLoad("11"));
	GamerFarm.Modules.ReplayOutcome rpPaused11 = await rpEngine11.LookAsync(rpDec2026, rpReady with { Paused = true }, CancellationToken.None);
	GamerFarm.Modules.ReplayOutcome rpAway11 = await rpEngine11.LookAsync(rpDec2026, rpReady with { Online = false }, CancellationToken.None);
	GamerFarm.Modules.ReplayOutcome rpNoWeb11 = await rpEngine11.LookAsync(rpDec2026, rpReady with { WebReady = false }, CancellationToken.None);
	Check("replay: paused, signed out or web session not ready - no request",
		(rpPaused11 == GamerFarm.Modules.ReplayOutcome.Waiting) && (rpAway11 == GamerFarm.Modules.ReplayOutcome.Waiting)
		&& (rpNoWeb11 == GamerFarm.Modules.ReplayOutcome.Waiting) && (rpWeb11.Asked.Count == 0));
	Check("replay: a look that waited uses no day up - the next look is still due", rpEngine11.NextLook == DateTime.MinValue);

	// A web call that throws: a failure, the year unclaimed, nothing escapes.
	BrokenReplayWeb rpWeb12 = new();
	GamerFarm.Modules.ReplayLedger rpLedger12 = RpLoad("12");
	var rpEngine12 = new GamerFarm.Modules.ReplayEngine(rpWeb12, () => new GamerFarm.Config.BotConfig(), () => RpSteamId, rpLedger12);
	GamerFarm.Modules.ReplayOutcome rpThrew12 = GamerFarm.Modules.ReplayOutcome.Off;
	Exception? rpEscaped12 = null;
	try {
		rpThrew12 = await rpEngine12.LookAsync(rpDec2026, rpReady, CancellationToken.None);
	} catch (Exception e) {
		rpEscaped12 = e;
	}
	Check("replay: a web call that throws is a failure, not a crash, the year stays unclaimed, and it backs off a few hours",
		(rpEscaped12 == null) && (rpThrew12 == GamerFarm.Modules.ReplayOutcome.Failed) && (rpLedger12.Year == null) && (rpWeb12.Asked == 1)
		&& (rpEngine12.NextLook - rpDec2026 >= TimeSpan.FromHours(2)) && (rpEngine12.NextLook - rpDec2026 <= TimeSpan.FromHours(6)), rpEscaped12?.Message ?? "");

	// An unreadable record is no record: it looks again rather than taking it for a claim.
	File.WriteAllText(RpLedger("13"), "{not json");
	FakeSaleWeb rpWeb13 = RpWeb();
	GamerFarm.Modules.ReplayLedger rpLedger13 = RpLoad("13");
	var rpEngine13 = RpEngine(rpWeb13, rpLedger13);
	GamerFarm.Modules.ReplayOutcome rpFollow13 = await rpEngine13.LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: an unreadable record is no record - the look goes ahead and can claim",
		(rpFollow13 == GamerFarm.Modules.ReplayOutcome.Claimed) && (rpWeb13.Asked.Count == 4) && (rpLedger13.Year == 2026));

	// A year from a bad clock (or a hand-edited file) is ignored; a plausible one is kept.
	File.WriteAllText(RpLedger("141"), """{"Year":9999,"At":"2026-12-16T12:00:00Z"}""");
	File.WriteAllText(RpLedger("142"), """{"Year":1999,"At":"2026-12-16T12:00:00Z"}""");
	int rpNextYear = DateTime.UtcNow.Year + 1;
	File.WriteAllText(RpLedger("143"), $"{{\"Year\":{rpNextYear},\"At\":\"2026-12-16T12:00:00Z\"}}");
	Check("replay: a year from a bad clock is ignored - a plausible one is kept",
		(RpLoad("141").Year == null) && (RpLoad("142").Year == null) && (RpLoad("143").Year == rpNextYear));

	// A claim whose state can't be saved: a failure, not a done year.
	string rpBlocked = Path.Combine(rpRoot, "blocked");
	File.WriteAllText(rpBlocked, "not a folder");
	FakeSaleWeb rpWeb15 = RpWeb();
	GamerFarm.Modules.ReplayLedger rpLedger15 = GamerFarm.Modules.ReplayLedger.Load(Path.Combine(rpBlocked, "replay.json"));
	var rpEngine15 = RpEngine(rpWeb15, rpLedger15);
	GamerFarm.Modules.ReplayOutcome rpSave15 = await rpEngine15.LookAsync(rpDec2026, rpReady, CancellationToken.None);
	Check("replay: a claim whose state can't be saved is a failure - not taken for done, and retried in a few hours",
		(rpSave15 == GamerFarm.Modules.ReplayOutcome.Failed) && (rpLedger15.Year == null) && (rpWeb15.Asked.Count == 4)
		&& (rpEngine15.NextLook - rpDec2026 >= TimeSpan.FromHours(2)) && (rpEngine15.NextLook - rpDec2026 <= TimeSpan.FromHours(6)));

	// 'freeitems' asks now: the switches don't stand in the way, the year's record does.
	FakeSaleWeb rpWeb16 = RpWeb();
	GamerFarm.Modules.ReplayLedger rpLedger16 = RpLoad("161");
	var rpEngine16 = RpEngine(rpWeb16, rpLedger16, () => new GamerFarm.Config.BotConfig { SaleEvents = false, ClaimReplayBadge = false });
	GamerFarm.Modules.ReplayOutcome rpNow16 = await rpEngine16.TryNowAsync(rpDec2026, CancellationToken.None);
	GamerFarm.Modules.ReplayOutcome rpNowAgain16 = await rpEngine16.TryNowAsync(rpDec2026, CancellationToken.None);
	Check("replay: 'freeitems' tries now whatever the switches say - once; the year's record stops the second",
		(rpNow16 == GamerFarm.Modules.ReplayOutcome.Claimed) && (rpNowAgain16 == GamerFarm.Modules.ReplayOutcome.Done)
		&& (rpLedger16.Year == 2026) && (rpWeb16.Asked.Count == 4));

	// The 'events' line and the card line, every state.
	string RpEvents(GamerFarm.Modules.ReplayOutcome last, int? doneYear, DateTime? doneAt, DateTime? lastLook, DateTime nextLook) =>
		GamerFarm.Modules.ReplayReport.Events(2026, doneYear, doneAt, lastLook, nextLook, last).ToEnglish();
	string RpStatus(GamerFarm.Modules.ReplayOutcome last, int? doneYear) =>
		GamerFarm.Modules.ReplayReport.Status(2026, doneYear, last).ToEnglish();

	Check("replay: 'events' says a claimed year, with when",
		RpEvents(GamerFarm.Modules.ReplayOutcome.Done, 2026, rpDec2026, rpDec2026, rpDec2026).StartsWith("Steam Replay: 2026 badge claimed", StringComparison.Ordinal));
	Check("replay: 'events' says not looked yet, not out yet, not earned yet, sign-in, couldn't look and waiting",
		RpEvents(GamerFarm.Modules.ReplayOutcome.Off, null, null, null, default).Contains("not looked yet", StringComparison.Ordinal)
		&& RpEvents(GamerFarm.Modules.ReplayOutcome.NotOut, null, null, rpDec2026, rpDec2026.AddHours(24)).Contains("not out yet - next look", StringComparison.Ordinal)
		&& RpEvents(GamerFarm.Modules.ReplayOutcome.NotEarned, null, null, rpDec2026, rpDec2026.AddHours(24)).Contains("not earned yet - next look", StringComparison.Ordinal)
		&& RpEvents(GamerFarm.Modules.ReplayOutcome.SignIn, null, null, rpDec2026, rpDec2026.AddHours(6)).Contains("sign-in page", StringComparison.Ordinal)
		&& RpEvents(GamerFarm.Modules.ReplayOutcome.Failed, null, null, rpDec2026, rpDec2026.AddHours(6)).Contains("couldn't look", StringComparison.Ordinal)
		&& RpEvents(GamerFarm.Modules.ReplayOutcome.Waiting, null, null, rpDec2026, rpDec2026).Contains("waiting for the account", StringComparison.Ordinal));
	Check("replay: the account card's line for not out, not earned, sign-in and failure - and nothing once claimed",
		(RpStatus(GamerFarm.Modules.ReplayOutcome.NotOut, null) == "Steam Replay 2026: not out yet")
		&& (RpStatus(GamerFarm.Modules.ReplayOutcome.NotEarned, null) == "Steam Replay 2026: badge not earned yet")
		&& (RpStatus(GamerFarm.Modules.ReplayOutcome.SignIn, null) == "Steam Replay 2026: sign-in needed")
		&& (RpStatus(GamerFarm.Modules.ReplayOutcome.Failed, null) == "Steam Replay 2026: couldn't look")
		&& (RpStatus(GamerFarm.Modules.ReplayOutcome.Claimed, null).Length == 0) && (RpStatus(GamerFarm.Modules.ReplayOutcome.Claimed, 2026).Length == 0));

	// The setting: on by default, translated everywhere.
	Check("replay: on by default, like the other free things", new GamerFarm.Config.BotConfig().ClaimReplayBadge && GamerFarm.Config.Settings.BotDefaults.ClaimReplayBadge);
	Check("replay: the setting is a real one, advanced, under Sale events → Steam Replay, shown while Steam events are on",
		GamerFarm.Config.Settings.FindBot("ClaimReplayBadge") is { Kind: GamerFarm.Config.SettingKind.Bool, Advanced: true, Section: "Free stuff", Part: "Sale events", Group: "Steam Replay", ShowWhen: "SaleEvents=true" } rpSet
		&& (rpSet.Tooltip.Length > 40));
	string rpRepo = "";

	for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir != null; dir = dir.Parent) {
		if (File.Exists(Path.Combine(dir.FullName, "src", "GamerFarm", "wwwroot", "app.js"))) {
			rpRepo = dir.FullName;

			break;
		}
	}

	List<string> rpUntranslated = [];

	foreach (string lang in new[] { "de", "es", "fr", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-CN" }) {
		using System.Text.Json.JsonDocument pack = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(rpRepo, "src", "GamerFarm", "wwwroot", "lang", lang + ".json")));

		if (!pack.RootElement.GetProperty("settings").TryGetProperty("ClaimReplayBadge", out System.Text.Json.JsonElement entry)
			|| string.IsNullOrWhiteSpace(entry.GetProperty("label").GetString()) || string.IsNullOrWhiteSpace(entry.GetProperty("tip").GetString())) {
			rpUntranslated.Add(lang);
		}
	}

	Check("replay: the new setting's name and explanation are in every language pack", rpUntranslated.Count == 0, string.Join(",", rpUntranslated));

	// The report's copy is taken while the look still holds its turn - there is no snapshot outside it to mix two looks.
	string rpSrc = File.ReadAllText(Path.Combine(rpRepo, "src", "GamerFarm", "Modules", "ReplayBadge.cs"));
	Check("replay: the report's snapshot is taken inside the look's turn, not between two",
		rpSrc.Contains("T result = await work().ConfigureAwait(false);", StringComparison.Ordinal)
		&& rpSrc.Contains("Look look = Snapshot();", StringComparison.Ordinal) && !rpSrc.Contains("SaveLook", StringComparison.Ordinal));

	// The module's own 'events' line, and that the setting is wired to it.
	string rpRealRoot = GamerFarm.Config.ConfigStore.Root;
	string rpTmp = Path.Combine(TestTemp.Folder, "replay-report-" + Guid.NewGuid().ToString("N")[..8]);
	GamerFarm.Config.ConfigStore.UseRoot(rpTmp);

	try {
		var rpBot = new GamerFarm.Core.Bot("replay-report", new GamerFarm.Config.BotConfig());
		var rpModule = new GamerFarm.Modules.ReplayBadge(rpBot);
		Check("replay: 'events' has a line for it, before it has looked, and the card says nothing yet",
			rpModule.Report() is [string line] && line.Contains("Steam Replay", StringComparison.Ordinal) && line.Contains("not looked yet", StringComparison.Ordinal)
			&& (rpModule.Status.Length == 0));
		rpBot.Cfg.ClaimReplayBadge = false;
		Check("replay: ...and says what to turn on when it's off", rpModule.Report() is [string off] && off.Contains("off", StringComparison.Ordinal));
		rpBot.Cfg.ClaimReplayBadge = true;
		rpBot.Cfg.SaleEvents = false;
		Check("replay: with Steam events off it leaves the line to the events report", rpModule.Report().Count == 0);
	} finally {
		GamerFarm.Config.ConfigStore.UseRoot(rpRealRoot);
		TestTemp.Gone(rpTmp);
	}

	TestTemp.Gone(rpRoot);
}

// ── Steam Family - a stale "in use" from before a reconnect, the wait after they stop, and the reason shown ──────
internal static async Task Block224Async() {
	const BindingFlags EI = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	const ulong eOwnerA = 76561190000000101UL, ePlayer = 76561190000000201UL;
	Type eLibT = typeof(GamerFarm.Core.Library);
	GamerFarm.Core.Library ESetLibrary(GamerFarm.Core.Bot b, params GamerFarm.Core.Library.Entry[] entries) {
		List<GamerFarm.Core.Library.Entry> list = [.. entries];
		eLibT.GetField("_games", EI)!.SetValue(b.Library, list);
		eLibT.GetField("_byApp", EI)!.SetValue(b.Library, list.ToDictionary(static e => e.AppId));
		eLibT.GetProperty("Ready")!.SetValue(b.Library, true);
		return b.Library;
	}
	MethodInfo eNote = eLibT.GetMethod("NoteFamilyRunning", EI)!;
	void EPush(GamerFarm.Core.Library lib, params (uint App, ulong Member, ulong Owner)[] playing) =>
		eNote.Invoke(lib, [playing.GroupBy(static p => p.App).Select(static g => (g.Key, (IEnumerable<(ulong, ulong)>) g.Select(static p => (p.Member, p.Owner)).ToList())).ToList()]);
	void ECall(GamerFarm.Core.Library lib, string method) => eLibT.GetMethod(method, EI)!.Invoke(lib, []);
	void EAway(GamerFarm.Core.Library lib, TimeSpan ago) => eLibT.GetField("_signedOutAt", EI)!.SetValue(lib, (DateTime?) DateTime.UtcNow.Subtract(ago));
	async Task ESignIn(GamerFarm.Core.Library lib) {
		ECall(lib, "NoteSignedIn");
		if (eLibT.GetProperty("LastPictureAsk", EI)!.GetValue(lib) is Task eT) {
			await eT.WaitAsync(TimeSpan.FromSeconds(10));
		}
	}

	var eCfg = new GamerFarm.Config.BotConfig { IncludeFamilyLibrary = true };
	var eBot = new GamerFarm.Core.Bot("e-family", eCfg);
	GamerFarm.Core.Library eLib = ESetLibrary(eBot,
		new(1808500, "ARC Raiders", 19104, DateTime.MinValue, eOwnerA), new(730, "Counter-Strike 2", 9000, DateTime.MinValue, 0));
	eLibT.GetField("_copyOwners", EI)!.SetValue(eLib, new Dictionary<uint, ulong[]> { [1808500] = [eOwnerA] });
	var eFake = new FakeFamily();
	eLibT.GetProperty("Family", EI)!.SetValue(eLib, eFake);
	eLibT.GetProperty("PushWait", EI)!.SetValue(eLib, TimeSpan.FromMilliseconds(300));

	Check("family: nothing in the picture - a family game is free", !eLib.FamilyIsPlaying(1808500) && (eLib.CopyFor(1808500).State == GamerFarm.Core.Library.CopyState.Free));
	EPush(eLib, (1808500, ePlayer, eOwnerA));
	Check("family: somebody on its only copy - left out, and the reason says so with the wait",
		eLib.FamilyIsPlaying(1808500) && (eLib.FamilyReason(1808500).ToEnglish() == "ARC Raiders left out - someone in your Steam Family is playing it (back 20 min after they stop)"),
		eLib.FamilyReason(1808500).ToEnglish());

	// Kicked by the owner's own client, back a minute later - but here the game stopped half an hour ago, while it was away.
	ECall(eLib, "NoteSignedOut");
	EAway(eLib, TimeSpan.FromMinutes(30));
	Check("family: signed out, the old 'in use' is kept until Steam says otherwise - and says it's from before the reconnect",
		eLib.FamilyIsPlaying(1808500) && (eLib.CopyFor(1808500).State == GamerFarm.Core.Library.CopyState.Unconfirmed)
		&& eLib.FamilyReason(1808500).ToEnglish().Contains("was playing it before the reconnect; asking Steam again", StringComparison.Ordinal));
	eFake.OnAsk = () => { EPush(eLib); return true; };   // Steam answers the ask with the current picture: nothing running
	await ESignIn(eLib);
	Check("family: a stale 'in use' from before a reconnect no longer blocks the game after a fresh sign-in (Steam is asked, it answers)",
		!eLib.FamilyIsPlaying(1808500) && (eFake.Asks == 1), $"{eLib.CopyFor(1808500)} asks {eFake.Asks}");

	ECall(eLib, "NoteSignedOut");
	EAway(eLib, TimeSpan.FromMinutes(30));
	eFake.OnAsk = () => { EPush(eLib, (1808500, ePlayer, eOwnerA)); return true; };
	await ESignIn(eLib);
	Check("family: ...a real one still does", eLib.FamilyIsPlaying(1808500) && (eLib.CopyFor(1808500).State == GamerFarm.Core.Library.CopyState.InUse));

	// Stopped while it was away for only five minutes: the wait counts from when it went out of sight, not from now.
	ECall(eLib, "NoteSignedOut");
	EAway(eLib, TimeSpan.FromMinutes(5));
	eFake.OnAsk = () => { EPush(eLib); return true; };
	await ESignIn(eLib);
	var eBack = eLib.CopyFor(1808500);
	Check("family: stopped during a short reconnect - the 20-minute wait counts from the sign-out, and the reason says when it's back",
		(eBack.State == GamerFarm.Core.Library.CopyState.JustStopped) && (eBack.BackAt is { } eAt) && (Math.Abs((eAt - DateTime.UtcNow).TotalMinutes - 15) < 1)
		&& eLib.FamilyReason(1808500).ToEnglish().StartsWith("ARC Raiders left out - someone in your Steam Family just stopped playing it (back at ", StringComparison.Ordinal),
		$"{eBack} / {eLib.FamilyReason(1808500).ToEnglish()}");

	eCfg.FamilyWaitMinutes = 0;
	Check("family wait: 0 - a game is free the moment they stop", !eLib.FamilyIsPlaying(1808500));
	EPush(eLib, (1808500, ePlayer, eOwnerA));
	Check("family wait: 0 - the reason doesn't promise a wait", eLib.FamilyReason(1808500).ToEnglish() == "ARC Raiders left out - someone in your Steam Family is playing it");
	eCfg.FamilyWaitMinutes = 5;
	EPush(eLib);
	Check("family wait: the setting is the wait (5 minutes)", eLib.CopyFor(1808500).BackAt is { } eFive && (Math.Abs((eFive - DateTime.UtcNow).TotalMinutes - 5) < 0.5));
	eCfg.FamilyWaitMinutes = 20;

	// Steam takes the ask but never sends the picture: the old one stands (safe), and it asks again.
	EPush(eLib, (1808500, ePlayer, eOwnerA));
	ECall(eLib, "NoteSignedOut");
	EAway(eLib, TimeSpan.FromMinutes(30));
	eFake.Asks = 0;
	eFake.OnAsk = static () => true;
	ECall(eLib, "NoteSignedIn");
	await Task.Delay(TimeSpan.FromSeconds(2));
	Check("family: Steam never sends the picture - the old 'in use' stands, and it asks again rather than once",
		eLib.FamilyIsPlaying(1808500) && (eFake.Asks >= 2), $"{eFake.Asks}");
	ECall(eLib, "NoteSignedOut");   // ends that sign-in's asking
	await Task.Delay(TimeSpan.FromMilliseconds(500));

	eFake.Asks = 0;
	eCfg.IncludeFamilyLibrary = false;
	await ESignIn(eLib);
	Check("family: shared games off - Steam isn't asked at sign-in", eFake.Asks == 0);
	eCfg.IncludeFamilyLibrary = true;

	eFake.Group = 0;
	eLibT.GetProperty("FamilyGroupId")!.SetValue(eLib, 0UL);
	ECall(eLib, "NoteSignedOut");
	await ESignIn(eLib);
	Check("family: no longer in a family - nothing anybody plays is in the way", !eLib.FamilyIsPlaying(1808500));
	eFake.Group = 4242;

	string eFamilySrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Family.cs"));
	string eBotSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Bot.cs"));
	Check("family: the picture is asked for with GetFamilyGroup's send_running_apps after every sign-in, and marked old at every sign-out",
		eFamilySrc.Contains("new CFamilyGroups_GetFamilyGroup_Request { family_groupid = familyId, send_running_apps = true }", StringComparison.Ordinal)
		&& eBotSrc.Contains("Library.NoteSignedIn();", StringComparison.Ordinal) && eBotSrc.Contains("Library.NoteSignedOut();", StringComparison.Ordinal)
		&& eBotSrc.Contains("(m.member_steamid, m.owner_steamid)", StringComparison.Ordinal));
}

// ── Steam Family - borrowing another member's free copy (SetPreferredLender) ────────────────────────────────────
internal static async Task Block225Async() {
	const BindingFlags EI = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
	const ulong eAlice = 76561190000000301UL, eBob = 76561190000000302UL, eCarol = 76561190000000303UL;
	Type eLibT = typeof(GamerFarm.Core.Library);
	MethodInfo eNote = eLibT.GetMethod("NoteFamilyRunning", EI)!;
	(GamerFarm.Core.Bot Bot, GamerFarm.Core.Library Lib, FakeFamily Fake) EFresh(params ulong[] owners) {
		var b = new GamerFarm.Core.Bot("e-borrow", new GamerFarm.Config.BotConfig { IncludeFamilyLibrary = true });
		List<GamerFarm.Core.Library.Entry> list = [new(1808500, "ARC Raiders", 19104, DateTime.MinValue, owners[0]), new(730, "Counter-Strike 2", 9000, DateTime.MinValue, 0)];
		eLibT.GetField("_games", EI)!.SetValue(b.Library, list);
		eLibT.GetField("_byApp", EI)!.SetValue(b.Library, list.ToDictionary(static e => e.AppId));
		eLibT.GetProperty("Ready")!.SetValue(b.Library, true);
		eLibT.GetField("_copyOwners", EI)!.SetValue(b.Library, new Dictionary<uint, ulong[]> { [1808500] = owners });
		var fake = new FakeFamily();
		fake.Names[eAlice] = "Alice";
		fake.Names[eBob] = "Bob";
		eLibT.GetProperty("Family", EI)!.SetValue(b.Library, fake);
		return (b, b.Library, fake);
	}
	void EPush(GamerFarm.Core.Library lib, params (uint App, ulong Member, ulong Owner)[] playing) =>
		eNote.Invoke(lib, [playing.GroupBy(static p => p.App).Select(static g => (g.Key, (IEnumerable<(ulong, ulong)>) g.Select(static p => (p.Member, p.Owner)).ToList())).ToList()]);
	async Task EBorrowDone(GamerFarm.Core.Library lib) {
		if (eLibT.GetProperty("LastBorrow", EI)!.GetValue(lib) is Task eT) {
			await eT.WaitAsync(TimeSpan.FromSeconds(10));
		}
	}
	List<string> eLines = [];
	void ESaw(GamerFarm.Log.Entry e) {
		if (e.Source == "e-borrow") {
			lock (eLines) {
				eLines.Add(e.Said.ToEnglish());
			}
		}
	}
	GamerFarm.Log.Written += ESaw;

	try {
		// Alice's copy is in use by Carol; Bob's copy is free.
		var eOne = EFresh(eAlice, eBob);
		EPush(eOne.Lib, (1808500, eCarol, eAlice));
		Check("borrow: one copy busy, one free - not playable until the switch is made", eOne.Lib.FamilyIsPlaying(1808500) && !eOne.Lib.FamilyMayPlay(1808500));
		await EBorrowDone(eOne.Lib);
		Check("borrow: ...Steam is asked to lend Bob's copy of that one game, in this family - nothing else",
			eOne.Fake.Sets.SequenceEqual([(4242UL, 1808500u, eBob)]), string.Join(",", eOne.Fake.Sets));
		Check("borrow: ...and then it plays, on Bob's copy",
			eOne.Lib.FamilyMayPlay(1808500) && !eOne.Lib.FamilyIsPlaying(1808500) && (eOne.Lib.CopyFor(1808500) is { State: GamerFarm.Core.Library.CopyState.Borrowing, Lender: eBob }));
		Check("borrow: the log says it in plain words", eLines.Contains("ARC Raiders: Alice's copy is in use - borrowing Bob's free copy instead"), string.Join(" | ", eLines));
		eOne.Lib.FamilyMayPlay(1808500);
		Check("borrow: asked once, not on every pass", eOne.Fake.Sets.Count == 1);

		EPush(eOne.Lib, (1808500, eCarol, eAlice), (1808500, eBob, eBob));
		Check("borrow: Bob starts his own copy too - every copy busy, it's left out, nobody's copy is taken",
			!eOne.Lib.FamilyMayPlay(1808500) && (eOne.Lib.CopyFor(1808500).State == GamerFarm.Core.Library.CopyState.InUse) && (eOne.Fake.Sets.Count == 1));
		Check("borrow: ...and says why", eOne.Lib.FamilyReason(1808500).ToEnglish().StartsWith("ARC Raiders left out - someone in your Steam Family is playing it", StringComparison.Ordinal));
		EPush(eOne.Lib, (1808500, eCarol, eAlice));
		Check("borrow: Bob stops - his copy waits out the 20 minutes before it's borrowed again", !eOne.Lib.FamilyMayPlay(1808500)
			&& (eOne.Lib.CopyFor(1808500).State == GamerFarm.Core.Library.CopyState.InUse) && (eOne.Fake.Sets.Count == 1));

		// All copies busy from the start: skipped, said why, never a lender change.
		var eAll = EFresh(eAlice, eBob);
		EPush(eAll.Lib, (1808500, eCarol, eAlice), (1808500, eBob, eBob));
		Check("borrow: all copies busy - skipped, no lender change, and the reason says so",
			!eAll.Lib.FamilyMayPlay(1808500) && (eAll.Fake.Sets.Count == 0)
			&& (eAll.Lib.FamilyReason(1808500).ToEnglish() == "ARC Raiders left out - someone in your Steam Family is playing it (back 20 min after they stop)"));

		// The account's own copy: never a family question, never a lender change - whoever plays theirs.
		var eOwn = EFresh(eAlice, eBob);
		EPush(eOwn.Lib, (730, eCarol, eAlice));
		Check("borrow: its own copy - plays, and the lender is never touched",
			eOwn.Lib.FamilyMayPlay(730) && !eOwn.Lib.FamilyIsPlaying(730) && (eOwn.Lib.CopyFor(730).State == GamerFarm.Core.Library.CopyState.NotFamily) && (eOwn.Fake.Sets.Count == 0));

		// The setting off: as before - left out.
		var eOff = EFresh(eAlice, eBob);
		eOff.Bot.Cfg.BorrowFamilyCopy = false;
		EPush(eOff.Lib, (1808500, eCarol, eAlice));
		Check("borrow: switched off - left out as before, no lender change", !eOff.Lib.FamilyMayPlay(1808500) && (eOff.Fake.Sets.Count == 0)
			&& (eOff.Lib.CopyFor(1808500).State == GamerFarm.Core.Library.CopyState.InUse));
		Check("borrow: on by default, and the wait is 20 minutes", new GamerFarm.Config.BotConfig().BorrowFamilyCopy && (new GamerFarm.Config.BotConfig().FamilyWaitMinutes == 20));

		// Already set to Bob: nothing changed, it just plays.
		var eSet = EFresh(eAlice, eBob);
		eSet.Fake.Preferred = new() { [1808500] = eBob };
		EPush(eSet.Lib, (1808500, eCarol, eAlice));
		eSet.Lib.FamilyMayPlay(1808500);
		await EBorrowDone(eSet.Lib);
		Check("borrow: Bob's copy already the one it borrows - no change sent, and it plays", (eSet.Fake.Sets.Count == 0) && eSet.Lib.FamilyMayPlay(1808500));

		// Steam says no: left out with the reason, and not asked again straight away.
		var eNo = EFresh(eAlice, eBob);
		eNo.Fake.SetResult = SteamKit2.EResult.AccessDenied;
		EPush(eNo.Lib, (1808500, eCarol, eAlice));
		eNo.Lib.FamilyMayPlay(1808500);
		await EBorrowDone(eNo.Lib);
		eNo.Lib.FamilyMayPlay(1808500);
		Check("borrow: Steam turns the switch down - left out, said why, not asked again on the next pass",
			(eNo.Lib.CopyFor(1808500).State == GamerFarm.Core.Library.CopyState.CantSwitch) && (eNo.Fake.Sets.Count == 1)
			&& eNo.Lib.FamilyReason(1808500).ToEnglish().Contains("Steam wouldn't lend another family member's copy", StringComparison.Ordinal));

		// A picture from before the reconnect: no borrowing on it - the "free" copy could be the one in use by now.
		var eStale = EFresh(eAlice, eBob);
		EPush(eStale.Lib, (1808500, eCarol, eAlice));
		eLibT.GetMethod("NoteSignedOut", EI)!.Invoke(eStale.Lib, []);
		Check("borrow: never on a picture from before the reconnect", !eStale.Lib.FamilyMayPlay(1808500) && (eStale.Fake.Sets.Count == 0)
			&& (eStale.Lib.CopyFor(1808500).State == GamerFarm.Core.Library.CopyState.Unconfirmed));

		// A copy Steam doesn't say the owner of: every copy counts as in use.
		var eUnknown = EFresh(eAlice, eBob);
		EPush(eUnknown.Lib, (1808500, eCarol, 0));
		Check("borrow: whose copy is in use isn't said - every copy counts as busy, nothing borrowed", !eUnknown.Lib.FamilyMayPlay(1808500) && (eUnknown.Fake.Sets.Count == 0));

		// Its own session in the push isn't somebody else's.
		var eSelf = EFresh(eAlice, eBob);
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(eSelf.Bot, 76561190000000999UL);
		EPush(eSelf.Lib, (1808500, 76561190000000999UL, eAlice));
		Check("borrow: its own play in the push isn't read as someone else's", eSelf.Lib.FamilyMayPlay(1808500) && (eSelf.Fake.Sets.Count == 0));
	} finally {
		GamerFarm.Log.Written -= ESaw;
	}
}
}
