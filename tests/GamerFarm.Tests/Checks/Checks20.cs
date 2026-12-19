using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>Part of the checks: one method a block, so the compiler never holds them all at once. Program.cs calls them in order.</summary>
internal static partial class Checks {
// ── 1.9.0: booster packs bought instead of cards only when they're EXPECTED to come out cheaper (PR #2, reworked) ──
// A pack is 3 random cards of the WHOLE set, so ceil(missing / 3) packs usually miss some of the missing cards - and those
// are bought anyway. The packs win only when the packs and the cards they're expected to leave cost a tenth less.
internal static async Task Block292Async() {
	// The maths on its own: an 8-card set, 1 pack - each missing card comes out with 1 - (7/8)^3, about 33%.
	Check("booster buy maths: a card of an 8-card set comes out of 1 pack about 33% of the time, of 2 about 55%",
		(Math.Abs(GamerFarm.Core.BoosterMath.HitChance(8, 1) - 0.330078125) < 1e-9) && (Math.Abs(GamerFarm.Core.BoosterMath.HitChance(8, 2) - (1 - Math.Pow(7.0 / 8, 6))) < 1e-9)
		&& (GamerFarm.Core.BoosterMath.HitChance(8, 0) == 0) && (GamerFarm.Core.BoosterMath.HitChance(0, 3) == 0));

	// The reported case: 4 of 8 missing at 0.08, packs at 0.25 - the old rule bought ceil(4/3) = 2 packs (0.50) "because
	// they're cheaper than 0.32 of cards"; expected, 1 pack and what it leaves is about 0.46, 2 packs about 0.64. Cards.
	var typical = GamerFarm.Core.BoosterMath.CheapestPacks(8, [8, 8, 8, 8], 25);
	Check("booster buy maths: 4 of 8 cards missing at 0.08 with packs at 0.25 - packs are expected to cost more (about 0.46), so the cards (0.32)",
		typical is { Packs: 1, Straight: 32, Wins: false } && (Math.Abs(typical.Expected - (25 + (32 * Math.Pow(7.0 / 8, 3)))) < 1e-9) && (Math.Abs(typical.LeftCards - (4 * Math.Pow(7.0 / 8, 3))) < 1e-9),
		$"{typical}");

	// A small set, a cheap pack: 4 of 5 missing at 0.20, packs at 0.10 - 3 packs leave each card 0.8^9 = 13.4% of the time:
	// 0.30 + 0.80 x 0.134 = about 0.41, against 0.80 straight.
	var small = GamerFarm.Core.BoosterMath.CheapestPacks(5, [20, 20, 20, 20], 10);
	Check("booster buy maths: 4 of 5 missing at 0.20 with packs at 0.10 - 3 packs and about half a card left, about 0.41 against 0.80: packs",
		small is { Packs: 3, PacksCost: 30, Straight: 80, Wins: true } && (Math.Abs(small.LeftCards - (4 * Math.Pow(0.8, 9))) < 1e-9) && (Math.Abs(small.Expected - (30 + (80 * Math.Pow(0.8, 9)))) < 1e-9),
		$"{small}");
	Check("booster buy maths: the cheapest number of packs is tried from 1 to ceil(missing / 3) + 2 - never more",
		(GamerFarm.Core.BoosterMath.CheapestPacks(2, [100], 1) is { Packs: 3 }) && (GamerFarm.Core.BoosterMath.CheapestPacks(100, [.. Enumerable.Repeat(1000L, 90)], 1) is { Packs: GamerFarm.Core.BoosterMath.MaxPacks }));
	Check("booster buy maths: nothing to weigh - no card missing, no pack price, a missing card not priced, more missing than the set",
		(GamerFarm.Core.BoosterMath.CheapestPacks(5, [], 10) == null) && (GamerFarm.Core.BoosterMath.CheapestPacks(5, [20], 0) == null)
		&& (GamerFarm.Core.BoosterMath.CheapestPacks(5, [20, 0], 10) == null) && (GamerFarm.Core.BoosterMath.CheapestPacks(2, [20, 20, 20], 10) == null));
	Check("booster buy maths: packs must beat the cards by a tenth - 9.00 expected against 10.00 straight is enough, 9.01 isn't",
		new GamerFarm.Core.BoosterMath.PackBuy(1, 900, 0, 0, 1000).Wins && !new GamerFarm.Core.BoosterMath.PackBuy(1, 901, 0, 0, 1000).Wins
		&& !new GamerFarm.Core.BoosterMath.PackBuy(0, 0, 0, 0, 1000).Wins);

	// The plan, against a fake market (CAD, no tax): "Eight" misses 4 of 8 at 0.08 with packs at 0.25; "Five" misses 4 of 5
	// at 0.20 with packs at 0.10.
	FakeCardMarket BpMarket() {
		var m = new FakeCardMarket();
		var eight = Enumerable.Range(1, 8).Select(static i => $"500-Card {i}").ToList();
		var five = Enumerable.Range(1, 5).Select(static i => $"600-Card {i}").ToList();
		m.Sets[500] = new GamerFarm.Modules.CardSet(500, "Eight", eight, eight.ToDictionary(static c => c, static _ => 5));
		m.Sets[600] = new GamerFarm.Modules.CardSet(600, "Five", five, five.ToDictionary(static c => c, static _ => 5));
		m.Held[500] = eight.Take(4).ToDictionary(static c => c, static _ => 1);
		m.Held[600] = new() { ["600-Card 1"] = 1 };
		foreach (string c in eight) {
			m.Books[c] = FakeCardMarket.B(8);
		}

		foreach (string c in five) {
			m.Books[c] = FakeCardMarket.B(20);
		}

		m.Books[GamerFarm.Modules.GemsChoice.PackHash(500, "Eight")] = FakeCardMarket.B(25);
		m.Books[GamerFarm.Modules.GemsChoice.PackHash(600, "Five")] = FakeCardMarket.B(10);
		return m;
	}

	string bpRoot = Path.Combine(Path.GetTempPath(), "nf-bpbuy-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(bpRoot, "config", "state"));
	GamerFarm.Modules.BuyLedger BpLedger() => new(Path.Combine(bpRoot, "config", "state", "buy-" + Guid.NewGuid().ToString("N") + ".json"));
	async Task<GamerFarm.Modules.BuyPlan> BpPlan(bool packs, FakeCardMarket m, GamerFarm.Modules.BuyLedger? ledger = null) =>
		await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = packs, BuyFullSets = false }, m, GamerFarm.Modules.SwapCost.None,
			ledger ?? BpLedger(), null, DateTime.UtcNow, CancellationToken.None);

	var bpPlan = await BpPlan(true, BpMarket());
	var bpEight = bpPlan.Steps.FirstOrDefault(static s => s.App == 500);
	var bpFive = bpPlan.Steps.FirstOrDefault(static s => s.App == 600);
	Check("plan buying packs: 4 of 8 missing with packs at typical prices - NOT bought as packs, the 4 cards (0.32)",
		bpEight is { IsPack: false, Cost: 32 } && (bpEight.Cards.Count == 4) && bpPlan.Skipped.Any(static s => s.StartsWith("Eight: its booster packs don't come out cheaper", StringComparison.Ordinal)),
		string.Join(" | ", bpPlan.Steps.Select(static s => $"{s.Game} pack={s.IsPack}x{s.Packs}@{s.Cost}")) + " / " + string.Join("; ", bpPlan.Skipped));
	Check("plan buying packs: a small set with a very cheap pack - bought as 3 packs (0.30 now), ranked at about 0.41 with what they leave, the 4 cards kept as what they stand in for",
		bpFive is { IsPack: true, Packs: 3, PackCents: 10, Cost: 30, Straight: 80, LevelCost: 41 } && (bpFive.Cards.Count == 4) && (bpFive.PackHash == GamerFarm.Modules.GemsChoice.PackHash(600, "Five"))
		&& (Math.Abs(bpFive.LeftCards - (4 * Math.Pow(0.8, 9))) < 1e-9) && (bpFive.XpPerUnit == 10_000 / 41) && (bpPlan.PackCount == 3) && (bpPlan.CardCount == 4)
		&& bpPlan.Notes.Any(static n => n.StartsWith("Five: booster packs instead of its missing cards - 3 pack(s) at 0.10 CAD are expected to leave 0.5 of its 4 missing card(s), about 0.41 CAD in all - the cards straight 0.80 CAD", StringComparison.Ordinal)),
		$"{bpFive} / " + string.Join("; ", bpPlan.Notes));
	Check("plan buying packs: off - the same market buys both sets' cards", (await BpPlan(false, BpMarket())).Steps.All(static s => !s.IsPack));

	// A pack it bought that isn't opened yet: nothing more is bought for that game until it is (or 2 days pass).
	var bpWaitLedger = BpLedger();
	bpWaitLedger.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, GamerFarm.Modules.GemsChoice.PackHash(600, "Five"), Key: "p1", Pack: true));
	var bpWaitPlan = await BpPlan(true, BpMarket(), bpWaitLedger);
	var bpOldLedger = BpLedger();
	bpOldLedger.Add(new(DateTime.UtcNow.AddDays(-3), 10, 20, 600, GamerFarm.Modules.GemsChoice.PackHash(600, "Five"), Key: "p2", Pack: true));
	Check("plan buying packs: a game whose bought pack isn't opened yet buys nothing meanwhile - past 2 days it buys again",
		bpWaitPlan.Steps.All(static s => s.App != 600) && bpWaitPlan.Skipped.Any(static s => s.Contains("the booster packs it bought are opened first", StringComparison.Ordinal))
		&& (await BpPlan(true, BpMarket(), bpOldLedger)).Steps.Any(static s => s.App == 600),
		string.Join("; ", bpWaitPlan.Skipped));

	// A missing card nobody sells: the set isn't planned at all, packs or not - never packs on half a price list.
	var bpUnpriced = BpMarket();
	bpUnpriced.Books["600-Card 5"] = FakeCardMarket.B(0, 0);
	Check("plan buying packs: a missing card nobody sells - nothing for that set, never packs on a guess",
		(await BpPlan(true, bpUnpriced)).Steps.All(static s => s.App != 600));

	// ── a pack bought instead of cards is never sold, sent or traded away before buying opens it ──
	// "Five" (600): a pack bought an hour ago, the pack held before the order (70) known. Held now: 70, the new 71, and a
	// pack of another game (72). Settings that would otherwise sell it: "Packs it doesn't open" sell, new packs not held back.
	var guardLedger = BpLedger();
	guardLedger.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, GamerFarm.Modules.GemsChoice.PackHash(600, "Five"), Key: "g1", Before: ["70"], Pack: true));
	var guardIds = guardLedger.BoughtPackIds([(70ul, 600u), (71ul, 600u), (72ul, 601u)], DateTime.UtcNow);
	var guardOld = BpLedger();
	guardOld.Add(new(DateTime.UtcNow.AddDays(-3), 10, 20, 600, GamerFarm.Modules.GemsChoice.PackHash(600, "Five"), Key: "g2", Before: ["70"], Pack: true));
	var guardOpened = BpLedger();
	guardOpened.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, GamerFarm.Modules.GemsChoice.PackHash(600, "Five"), Key: "g3", Before: ["70"], Pack: true, Opened: true, Asset: "71"));
	Check("bought packs guarded: only the new copy of the bought pack's game - not the one held before, not another game's; none once opened or 2 days on",
		guardIds.SetEquals([71ul]) && (guardOld.BoughtPackIds([(71ul, 600u)], DateTime.UtcNow).Count == 0) && (guardOpened.BoughtPackIds([(71ul, 600u)], DateTime.UtcNow).Count == 0),
		string.Join(",", guardIds));

	var guardCfg = new GamerFarm.Config.BotConfig { SpareItems = true, BoosterUnopened = 2, BoosterOpenNewDays = 0, OpenBoosterPacks = 0 };
	GamerFarm.Core.SpareItem GuardPack(ulong id, uint game) => new(id, game, GamerFarm.Core.SpareKind.BoosterPack, $"{game}-Five Booster Pack", "Five Booster Pack", true, true);
	List<GamerFarm.Core.SpareItem> guardItems = [GuardPack(70, 600), GuardPack(71, 600)];
	var guardPlan = GamerFarm.Core.Spare.PlanPacks(guardItems, guardCfg.OpenBoosterPacks, guardCfg.BoosterOpenNewDays, guardCfg.BoosterNeverOpen, _ => DateTime.UtcNow,
		new HashSet<ulong>(), _ => null, 24, DateTime.UtcNow, bought: guardIds);
	Check("bought packs guarded: with \"Packs it doesn't open\" on sell, spare items on and new packs not held back, the bought pack is planned OPEN (never sold) - the one held before stays the setting's",
		guardPlan.Single(static d => d.Pack.AssetId == 71) is { Open: true, Disposable: false } bp && bp.Why.ToEnglish().Contains("bought to level", StringComparison.Ordinal)
		&& guardPlan.Single(static d => d.Pack.AssetId == 70) is { Open: false, Disposable: true },
		string.Join(" | ", guardPlan.Select(static d => $"{d.Pack.AssetId} open={d.Open} disposable={d.Disposable} {d.Why.ToEnglish()}")));
	var guardBusy = GamerFarm.Core.Spare.PlanPacks(guardItems, 0, 0, [], _ => DateTime.UtcNow, new HashSet<ulong> { 71 }, _ => null, 24, DateTime.UtcNow, bought: guardIds);
	Check("bought packs guarded: one on the market or in a trade offer is still left alone (never opened from under it)",
		guardBusy.Single(static d => d.Pack.AssetId == 71) is { Open: false, Disposable: false });

	List<GamerFarm.Core.Looting.Item> guardSend = [
		new(70, 1, 0, 1, "Five Booster Pack", "Five Booster Pack", 753, 6, 600), new(71, 1, 0, 1, "Five Booster Pack", "Five Booster Pack", 753, 6, 600),
		new(80, 2, 0, 1, "Five Trading Card", "Card A", 753, 6, 600)];
	var guardSent = GamerFarm.Core.Looting.LeaveOwnPacks(guardSend, guardLedger.UnopenedPacks(DateTime.UtcNow), [], out int guardKept);
	string guardSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "Looting.cs")).Replace("\r\n", "\n");
	string guardRun = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "SpareRun.cs")).Replace("\r\n", "\n");
	Check("bought packs guarded: sending skips it (whatever \"Which items to send\" says) - the pack held before and the card still go; spare items' pack look passes them to the plan and marks them opened",
		(guardKept == 1) && guardSent.Select(static i => i.AssetId).SequenceEqual([70ul, 80ul])
		&& guardSrc.Contains("List<Item> wanted = LeaveOwnPacks(allowed.Where(i => WantedType(i.Type, types)), Modules.BuyLedger.Of(bot.Name).UnopenedPacks(DateTime.UtcNow),\n\t\t\tAutoPacks(bot), out int keptPacks);", StringComparison.Ordinal)
		&& guardRun.Contains("bought: bought);", StringComparison.Ordinal) && guardRun.Contains("buys.PackOpened(packGame.GetValueOrDefault(id), id, DateTime.UtcNow);", StringComparison.Ordinal),
		string.Join(",", guardSent.Select(static i => i.AssetId)));
	Check("bought packs guarded: opened by spare items, its purchase is marked opened with that copy - then nothing more is guarded",
		guardLedger.PackOpened(600, 71, DateTime.UtcNow) && guardLedger.All.Single() is { Opened: true, Asset: "71" } && (guardLedger.BoughtPackIds([(71ul, 600u)], DateTime.UtcNow).Count == 0));

	var guardNever = BpMarket();
	Check("plan buying packs: never packs for a game on \"Never open packs from these games\" - the cards",
		(await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, BuyFullSets = false, BoosterNeverOpen = [600] }, guardNever,
			GamerFarm.Modules.SwapCost.None, BpLedger(), null, DateTime.UtcNow, CancellationToken.None)).Steps.All(static s => !s.IsPack));

	// ── buying them for real (fakes): one pack, never "set complete", opened once it's in, the next look free to buy what's left ──
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.ConfigStore.UseRoot(bpRoot);
	bool wasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	var bpBot = new GamerFarm.Core.Bot("bp-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, BuyFullSets = false });

	try {
		// The preview says the pack choice with its numbers, so it can be checked before anything is bought.
		List<string> bpSaid = Commands.BuySaid(bpBot, GamerFarm.Modules.CardBuyer.Mode.Preview, new GamerFarm.Modules.CardBuyer.Result { Plan = bpPlan });
		Check("buy preview: the packs, what they stand in for, the cards they're expected to leave and the cost against the cards straight",
			bpSaid.Any(static l => l.EndsWith(": would buy 3 Five booster pack(s) for 0.30 CAD instead of its 4 missing card(s) (0.80 CAD) - level 0 to 1", StringComparison.Ordinal))
			&& bpSaid.Any(static l => l.Contains("3 × Five Booster Pack 0.10 CAD - 3 random cards of its 5 each; expected to leave about 0.5 missing card(s), about 0.11 CAD to buy afterwards: about 0.41 CAD in all, 0.80 CAD straight", StringComparison.Ordinal))
			&& bpSaid.Any(static l => l.Contains("would buy 4 of 8 cards for Eight for 0.32 CAD", StringComparison.Ordinal)),
			string.Join(" | ", bpSaid));

		// "Three": 3 cards, 2 held, the third at 0.30; a pack at 0.10 brings it 1 - (2/3)^3 = 70% of the time: about 0.19 in all.
		string packHash = GamerFarm.Modules.GemsChoice.PackHash(700, "Three");
		var inner = new FakeCardMarket();
		var bpThree = new List<string> { "700-A", "700-B", "700-C" };
		inner.Sets[700] = new GamerFarm.Modules.CardSet(700, "Three", bpThree, bpThree.ToDictionary(static c => c, static _ => 5));
		inner.Held[700] = new() { ["700-A"] = 1, ["700-B"] = 1 };
		inner.Books["700-A"] = inner.Books["700-B"] = inner.Books["700-C"] = FakeCardMarket.B(30);
		inner.Books[packHash] = FakeCardMarket.B(10);
		var market = new ProofMarket(inner) { Assets = new() { [packHash] = ["70"] } };   // a pack of it held before: never the one opened
		inner.DuringBuy = () => market.Assets = new() { [packHash] = ["70", "71"] };
		GamerFarm.Core.Switches.Set(bpBot, GamerFarm.Core.Switches.Buy, true);
		var buyer = new GamerFarm.Modules.CardBuyer(bpBot, market, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock) { ProofWait = static () => TimeSpan.Zero };
		List<ulong> unpacked = [];
		bool openWorks = false;
		buyer.Unpack = (pack, _) => {
			unpacked.Add(pack.AssetId);
			return Task.FromResult((openWorks, openWorks ? new List<string> { "700-C", "700-A", "700-A" } : [], openWorks ? null : (string?) "Steam said no"));
		};

		var first = await buyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
		var entry = buyer.Ledger.All.SingleOrDefault();
		Check("buying packs: one pack bought, written down as a pack, at its price - and the set NOT said to be complete",
			(first.Bought.Count == 1) && first.Bought[0].Step.IsPack && (first.Bought[0].Card.Hash == packHash) && (first.Finished.Count == 0)
			&& entry is { Pack: true, Pending: false, Cents: 10, Opened: false, Before: ["70"] } && (inner.Orders.Count == 1) && (inner.Orders[0].Hash == packHash)
			&& !Commands.BuySaid(bpBot, GamerFarm.Modules.CardBuyer.Mode.Now, first).Any(static l => l.Contains("set complete", StringComparison.Ordinal))
			&& Commands.BuySaid(bpBot, GamerFarm.Modules.CardBuyer.Mode.Now, first).Any(static l => l.Contains("bought Three · 1 booster pack(s) · 0.10 CAD - opened once they're in", StringComparison.Ordinal)),
			first.Problem + " / " + string.Join(" | ", buyer.Ledger.All));
		Check("buying packs: a pack that can't be opened yet stays to open - only the new copy is tried, never the one held before",
			unpacked.SequenceEqual([71ul]) && buyer.Ledger.All.Single() is { Opened: false }, string.Join(",", unpacked));

		openWorks = true;
		var second = await buyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
		Check("buying packs: the next look opens it first, marks it opened with its copy - and buys nothing more for that game until the look after",
			unpacked.SequenceEqual([71ul, 71ul]) && buyer.Ledger.All.Single() is { Pack: true, Opened: true, Asset: "71" } && (second.Bought.Count == 0),
			string.Join(" | ", buyer.Ledger.All) + " / " + second.Problem);

		// ── the sweep: every other path that moves or opens a pack, against packs made here and packs bought ──
		// Opening bought packs never takes automatic "Make booster packs"' own copy (here one made to sell, 81) for a bought
		// one; and while one of automatic's packs of that game isn't found yet, which copy is which isn't known - it waits.
		string fiveHash = GamerFarm.Modules.GemsChoice.PackHash(600, "Five");
		var mixBot = new GamerFarm.Core.Bot("bpmix-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, BuyFullSets = false });
		var mixMem = new GamerFarm.Modules.BoosterPick.Memory();
		mixMem.Add(new GamerFarm.Modules.BoosterPick.OwnPack(600, "Five", 81, 70, DateTime.UtcNow, For: GamerFarm.Modules.BoosterPick.ToSell));
		mixMem.Save(mixBot.Name);
		var mixMarket = new ProofMarket(new FakeCardMarket()) { Assets = new() { [fiveHash] = ["70", "81", "82"] } };
		var mixBuyer = new GamerFarm.Modules.CardBuyer(mixBot, mixMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
		List<ulong> mixOpened = [];
		mixBuyer.Unpack = (pack, _) => {
			mixOpened.Add(pack.AssetId);
			return Task.FromResult((true, new List<string> { "600-Card 2" }, (string?) null));
		};
		mixBuyer.Ledger.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "m1", Before: ["70"], Pack: true));
		await mixBuyer.OpenBoughtPacksAsync(CancellationToken.None);
		Check("sweep: opening a bought pack never takes automatic's own (made to sell) for it - only the bought copy",
			mixOpened.SequenceEqual([82ul]) && mixBuyer.Ledger.All.Single() is { Opened: true, Asset: "82" }, string.Join(",", mixOpened));

		var unsureBot = new GamerFarm.Core.Bot("bpuns-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, BuyFullSets = false });
		var unsureMem = new GamerFarm.Modules.BoosterPick.Memory();
		unsureMem.Add(new GamerFarm.Modules.BoosterPick.OwnPack(600, "Five", 0, 70, DateTime.UtcNow));
		unsureMem.Save(unsureBot.Name);
		var unsureBuyer = new GamerFarm.Modules.CardBuyer(unsureBot, new ProofMarket(new FakeCardMarket()) { Assets = new() { [fiveHash] = ["70", "82"] } },
			GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
		List<ulong> unsureOpened = [];
		unsureBuyer.Unpack = (pack, _) => {
			unsureOpened.Add(pack.AssetId);
			return Task.FromResult((true, new List<string>(), (string?) null));
		};
		unsureBuyer.Ledger.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "u1", Before: ["70"], Pack: true));
		await unsureBuyer.OpenBoughtPacksAsync(CancellationToken.None);
		Check("sweep: while automatic's own pack of that game isn't found in the inventory yet, the bought one waits (never a guess)",
			(unsureOpened.Count == 0) && unsureBuyer.Ledger.All.Single() is { Opened: false });

		// Buying never buys packs for a game automatic has a pack of its own of (to open or to sell).
		Check("sweep: never packs bought for a game automatic has a pack of its own waiting for - the cards",
			(await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, BuyFullSets = false }, BpMarket(), GamerFarm.Modules.SwapCost.None,
				BpLedger(), mixBot, DateTime.UtcNow, CancellationToken.None)).Steps.All(static s => !s.IsPack));

		// Sending: automatic's own packs too - by their id, and one not found yet as every pack of its game newer than it.
		List<GamerFarm.Core.Looting.Item> autoSend = [
			new(81, 1, 0, 1, "Five Booster Pack", "Five Booster Pack", 753, 6, 600), new(83, 1, 0, 1, "Seven Booster Pack", "Seven Booster Pack", 753, 6, 700),
			new(60, 1, 0, 1, "Seven Booster Pack", "Seven Booster Pack", 753, 6, 700), new(84, 1, 0, 1, "Nine Booster Pack", "Nine Booster Pack", 753, 6, 900)];
		var autoKept = GamerFarm.Core.Looting.LeaveOwnPacks(autoSend, [],
			[new GamerFarm.Modules.BoosterPick.OwnPack(600, "Five", 81, 70, DateTime.UtcNow, For: GamerFarm.Modules.BoosterPick.ToSell), new GamerFarm.Modules.BoosterPick.OwnPack(700, "Seven", 0, 70, DateTime.UtcNow)],
			out int autoLeft);
		Check("sweep: sending leaves out automatic's own packs (to open or to sell) - by id, or every newer pack of a game whose own isn't found yet; others go",
			(autoLeft == 2) && autoKept.Select(static i => i.AssetId).SequenceEqual([60ul, 84ul]), string.Join(",", autoKept.Select(static i => i.AssetId)));

		// The two new "Open booster packs" choices are stored as -1 and -2: a version from before 1.9.0 clamps to 0..2 and so
		// reads them as never - stored as 3 and 4 they read as always, every pack opened after going back.
		var openDef = GamerFarm.Config.Settings.FindBot("OpenBoosterPacks")!;
		var setWorst = new GamerFarm.Config.BotConfig();
		string? setError = GamerFarm.Config.Settings.Apply(setWorst, openDef, "even when only the cheapest three are worth more");
		Check("sweep: the new pack choices are -1 (worst pull) and -2 (either) - an older version reads them as never, not always; they weigh, open, and can be typed by name",
			(Math.Clamp(GamerFarm.Core.Spare.WorstPull, 0, 2) == 0) && (Math.Clamp(GamerFarm.Core.Spare.EitherPull, 0, 2) == 0)
			&& (GamerFarm.Core.Spare.PackChoice(-1) == 3) && (GamerFarm.Core.Spare.PackChoice(-2) == 4) && (GamerFarm.Core.Spare.PackChoice(2) == 2) && (GamerFarm.Core.Spare.PackChoice(7) == 2)
			&& GamerFarm.Core.Spare.WeighsPacks(-1) && GamerFarm.Core.Spare.WeighsPacks(-2) && GamerFarm.Core.Spare.WeighsPacks(1) && !GamerFarm.Core.Spare.WeighsPacks(2)
			&& GamerFarm.Core.Spare.OpensPacks(-1) && !GamerFarm.Core.Spare.OpensPacks(0)
			&& (setError == null) && (setWorst.OpenBoosterPacks == -1)
			&& GamerFarm.Config.Settings.ParseChoices(openDef).Select(static o => o.Value).SequenceEqual([0, 1, 2, -1, -2]),
			setError ?? "");
		var fateWorth = new GamerFarm.Modules.GemsChoice.PackWorth(600, "Five", 20, 10, 0, 30);   // the average 0.10 loses to 0.20 sealed, the worst 0.30 wins
		Check("sweep: what 'booster plan' says follows the stored choices - the worst pull for -1 and -2, the average for 1",
			GamerFarm.Modules.GemsChoice.Fate(new GamerFarm.Config.BotConfig { OpenBoosterPacks = -1 }, fateWorth, GamerFarm.Modules.GemsChoice.PackUse.OpenSell).StartsWith("your settings open it", StringComparison.Ordinal)
			&& GamerFarm.Modules.GemsChoice.Fate(new GamerFarm.Config.BotConfig { OpenBoosterPacks = -2 }, fateWorth, GamerFarm.Modules.GemsChoice.PackUse.OpenSell).StartsWith("your settings open it", StringComparison.Ordinal)
			&& !GamerFarm.Modules.GemsChoice.Fate(new GamerFarm.Config.BotConfig { OpenBoosterPacks = 1 }, fateWorth, GamerFarm.Modules.GemsChoice.PackUse.OpenSell).StartsWith("your settings open it", StringComparison.Ordinal));
		// ── review fixes: one copy a purchase, the Steam-level stop, the most per level, packs opened while buying is stopped, one pack set a look ──
		// 1. A purchase guards ONE copy - the oldest new one: a second new pack of the game (a drop, a trade) stays the owner's.
		var oneLedger = BpLedger();
		oneLedger.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "o1", Before: ["70"], Pack: true));
		var oneIds = oneLedger.BoughtPackIds([(70ul, 600u), (73ul, 600u), (71ul, 600u)], DateTime.UtcNow);
		var onePlan = GamerFarm.Core.Spare.PlanPacks([GuardPack(70, 600), GuardPack(71, 600), GuardPack(73, 600)], 0, 2, [], _ => DateTime.UtcNow,
			new HashSet<ulong>(), _ => null, 24, DateTime.UtcNow, bought: oneIds);
		Check("review: one pack bought and a second new pack of its game - only one (the oldest new) is forced open, the other is held back as new like any",
			oneIds.SetEquals([71ul]) && onePlan.Single(static d => d.Pack.AssetId == 71) is { Open: true }
			&& onePlan.Single(static d => d.Pack.AssetId == 73) is { Open: false } nd && nd.Why.ToEnglish().Contains("came in within", StringComparison.Ordinal)
			&& onePlan.Single(static d => d.Pack.AssetId == 70) is { Open: false },
			string.Join(",", oneIds) + " / " + string.Join(" | ", onePlan.Select(static d => $"{d.Pack.AssetId} open={d.Open} {d.Why.ToEnglish()}")));
		var twoLedger = BpLedger();
		twoLedger.Add(new(DateTime.UtcNow.AddHours(-2), 10, 20, 600, fiveHash, Key: "t1", Before: ["70"], Pack: true));
		twoLedger.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "t2", Before: ["70"], Pack: true, Asset: "75"));
		var twoIds = twoLedger.BoughtPackIds([(70ul, 600u), (71ul, 600u), (75ul, 600u), (76ul, 600u)], DateTime.UtcNow);
		var nullLedger = BpLedger();
		nullLedger.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "n1", Pack: true));
		var provenNull = BpLedger();
		provenNull.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "n2", Pack: true, Asset: "71"));
		Check("review: two purchases guard two copies - the proven one, then the oldest new for the other; not known what was held before - only a proven copy, never the old packs",
			twoIds.SetEquals([71ul, 75ul]) && (nullLedger.BoughtPackIds([(60ul, 600u), (71ul, 600u)], DateTime.UtcNow).Count == 0)
			&& provenNull.BoughtPackIds([(60ul, 600u), (71ul, 600u)], DateTime.UtcNow).SetEquals([71ul])
			&& !nullLedger.PackOpened(600, 60, DateTime.UtcNow) && nullLedger.All.Single() is { Opened: false },
			string.Join(",", twoIds));
		var nullBot = new GamerFarm.Core.Bot("bpnul-" + Guid.NewGuid().ToString("N")[..8], new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, BuyFullSets = false });
		var nullBuyer = new GamerFarm.Modules.CardBuyer(nullBot, new ProofMarket(new FakeCardMarket()) { Assets = new() { [fiveHash] = ["60", "61"] } },
			GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
		List<ulong> nullOpened = [];
		nullBuyer.Unpack = (pack, _) => {
			nullOpened.Add(pack.AssetId);
			return Task.FromResult((true, new List<string>(), (string?) null));
		};
		nullBuyer.Ledger.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "n3", Pack: true));
		await nullBuyer.OpenBoughtPacksAsync(CancellationToken.None);
		Check("review: a bought pack whose packs held before aren't known - the old packs of its game are never opened for it",
			(nullOpened.Count == 0) && nullBuyer.Ledger.All.Single() is { Opened: false }, string.Join(",", nullOpened));

		// 2. "Stop buying at Steam level", one badge level to go: a game with a bought pack still to open is that level.
		GamerFarm.Config.BotConfig StopCfg() => new() { CraftBadges = true, BuyBooster = true, BuyFullSets = false, BuyStopAtLevel = 20 };
		var stopMarket = BpMarket();
		stopMarket.SteamLevel = (19, 2900);
		var stopFree = await GamerFarm.Modules.BuyPlan.MakeAsync(StopCfg(), stopMarket, GamerFarm.Modules.SwapCost.None, BpLedger(), null, DateTime.UtcNow, CancellationToken.None);
		var stopLedger = BpLedger();
		stopLedger.Add(new(DateTime.UtcNow.AddHours(-1), 10, 20, 700, GamerFarm.Modules.GemsChoice.PackHash(700, "Seven"), Key: "s1", Before: [], Pack: true));
		var stopMarket2 = BpMarket();
		stopMarket2.SteamLevel = (19, 2900);
		var stopHeld = await GamerFarm.Modules.BuyPlan.MakeAsync(StopCfg(), stopMarket2, GamerFarm.Modules.SwapCost.None, stopLedger, null, DateTime.UtcNow, CancellationToken.None);
		Check("review: stop at a Steam level one badge level away - a bought pack not opened yet is that level: nothing more bought (without it, one level)",
			(stopFree.Steps.Count == 1) && (stopHeld.Steps.Count == 0) && (stopHeld.LevelsToBuy == 0)
			&& stopHeld.Notes.Any(static n => n.StartsWith("the sets it holds reach Steam level 20 once crafted", StringComparison.Ordinal)),
			$"{stopFree.Steps.Count} / {stopHeld.Steps.Count} · " + string.Join("; ", stopHeld.Notes));

		// 3. "Most to pay for one badge level" 0.50: "Duo", 8 cards, 2 missing at 0.25, packs at 0.10 - 2 packs expected about
		// 0.42 in all, but neither card about 1 time in 5, and then 0.70. The worst case must fit: the cards (0.50).
		FakeCardMarket DuoMarket() {
			var m = new FakeCardMarket();
			var duo = Enumerable.Range(1, 8).Select(static i => $"620-Card {i}").ToList();
			m.Sets[620] = new GamerFarm.Modules.CardSet(620, "Duo", duo, duo.ToDictionary(static c => c, static _ => 18));
			m.Held[620] = duo.Take(6).ToDictionary(static c => c, static _ => 1);
			foreach (string c in duo) {
				m.Books[c] = FakeCardMarket.B(25);
			}

			m.Books[GamerFarm.Modules.GemsChoice.PackHash(620, "Duo")] = FakeCardMarket.B(10);
			return m;
		}

		GamerFarm.Config.BotConfig CapCfg(float cap) => new() { CraftBadges = true, BuyBooster = true, BuyFullSets = false, BuyMaxLevelPrice = cap };
		var duoLoose = await GamerFarm.Modules.BuyPlan.MakeAsync(CapCfg(5f), DuoMarket(), GamerFarm.Modules.SwapCost.None, BpLedger(), null, DateTime.UtcNow, CancellationToken.None);
		var duoCapped = await GamerFarm.Modules.BuyPlan.MakeAsync(CapCfg(0.5f), DuoMarket(), GamerFarm.Modules.SwapCost.None, BpLedger(), null, DateTime.UtcNow, CancellationToken.None);
		Check("review: most per level 0.50 - packs only when packs and every missing card fit (0.20 + 0.50 = 0.70 doesn't): the 2 cards for 0.50; at 5.00, the 2 packs",
			duoLoose.Steps.SingleOrDefault() is { IsPack: true, Packs: 2, Cost: 20 }
			&& duoCapped.Steps.SingleOrDefault() is { IsPack: false, Cost: 50 } && (duoCapped.PackCount == 0)
			&& duoCapped.Skipped.Any(static s => s.StartsWith("Duo: its booster packs and every missing card after them could come to 0.70 CAD", StringComparison.Ordinal))
			&& !duoCapped.Notes.Any(static n => n.StartsWith("Duo: booster packs instead", StringComparison.Ordinal)),
			string.Join(" | ", duoCapped.Steps.Select(static s => $"pack={s.IsPack}x{s.Packs}@{s.Cost}")) + " / " + string.Join("; ", duoCapped.Skipped));
		// Packs bought for it before (0.20, opened): the cards they left (0.50) come on top - over 0.50, they wait. Crafted
		// since (the level done), the spend is over and the next level's cards are bought.
		var spentLedger = BpLedger();
		spentLedger.Add(new(DateTime.UtcNow.AddHours(-1), 20, 20, 620, GamerFarm.Modules.GemsChoice.PackHash(620, "Duo"), Key: "d1", Before: [], Pack: true, Opened: true, Asset: "90"));
		var duoSpent = await GamerFarm.Modules.BuyPlan.MakeAsync(CapCfg(0.5f), DuoMarket(), GamerFarm.Modules.SwapCost.None, spentLedger, null, DateTime.UtcNow, CancellationToken.None);
		var craftedLedger = BpLedger();
		craftedLedger.Add(new(DateTime.UtcNow.AddHours(-1), 20, 20, 620, GamerFarm.Modules.GemsChoice.PackHash(620, "Duo"), Key: "d2", Before: [], Pack: true, Opened: true, Asset: "90"));
		craftedLedger.Crafted(620, DateTime.UtcNow);
		var duoCrafted = await GamerFarm.Modules.BuyPlan.MakeAsync(CapCfg(0.5f), DuoMarket(), GamerFarm.Modules.SwapCost.None, craftedLedger, null, DateTime.UtcNow, CancellationToken.None);
		Check("review: most per level 0.50 with 0.20 spent on the game's packs - its last cards (0.50) wait (0.70 in all); its badge crafted since, they're bought",
			(duoSpent.Steps.Count == 0) && duoSpent.Skipped.Any(static s => s.StartsWith("Duo: 0.50 CAD more, after 0.20 CAD on its booster packs - more than the most to pay for one level", StringComparison.Ordinal))
			&& (spentLedger.PackSpend(DateTime.UtcNow).GetValueOrDefault(620u) == 20) && (craftedLedger.PackSpend(DateTime.UtcNow).Count == 0)
			&& duoCrafted.Steps.SingleOrDefault() is { App: 620, IsPack: false, Cost: 50 },
			string.Join("; ", duoSpent.Skipped) + " / " + string.Join(" | ", duoCrafted.Steps.Select(static s => $"{s.App} pack={s.IsPack}@{s.Cost}")));

		// 5. "Alpha" (5 cards, 4 missing at 0.30, packs at 0.15) is priced first and wins as packs, but its 3 packs (0.45) are
		// over the day's 0.25 - passed over. "Trio" (1 of 3 missing at 0.30, packs at 0.05) still gets the packs: 2 for 0.10.
		FakeCardMarket SlotMarket() {
			var m = new FakeCardMarket();
			var alpha = Enumerable.Range(1, 5).Select(static i => $"610-Card {i}").ToList();
			var trio = new List<string> { "630-A", "630-B", "630-C" };
			m.Sets[610] = new GamerFarm.Modules.CardSet(610, "Alpha", alpha, alpha.ToDictionary(static c => c, static _ => 25));
			m.Sets[630] = new GamerFarm.Modules.CardSet(630, "Trio", trio, trio.ToDictionary(static c => c, static _ => 120));
			m.Held[610] = new() { ["610-Card 1"] = 1 };
			m.Held[630] = new() { ["630-A"] = 1, ["630-B"] = 1 };
			foreach (string c in alpha.Concat(trio)) {
				m.Books[c] = FakeCardMarket.B(30);
			}

			m.Books[GamerFarm.Modules.GemsChoice.PackHash(610, "Alpha")] = FakeCardMarket.B(15);
			m.Books[GamerFarm.Modules.GemsChoice.PackHash(630, "Trio")] = FakeCardMarket.B(5);
			return m;
		}

		var slotTight = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, BuyFullSets = false, BuyMaxLevelPrice = 5f, BuyDailyLimit = 0.25f },
			SlotMarket(), GamerFarm.Modules.SwapCost.None, BpLedger(), null, DateTime.UtcNow, CancellationToken.None);
		var slotBoth = await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, BuyFullSets = false, BuyMaxLevelPrice = 5f, BuyDailyLimit = 10f },
			SlotMarket(), GamerFarm.Modules.SwapCost.None, BpLedger(), null, DateTime.UtcNow, CancellationToken.None);
		Check("review: a set priced as packs but passed over leaves the one pack set a look to the next - and with room for both, the second is bought as its cards",
			slotTight.Steps.SingleOrDefault() is { App: 630, IsPack: true, Packs: 2, Cost: 10 }
			&& (slotBoth.Steps.Count == 2) && slotBoth.Steps.Single(static s => s.App == 630).IsPack && slotBoth.Steps.Single(static s => s.App == 610) is { IsPack: false, Cost: 120 }
			&& slotBoth.Skipped.Any(static s => s == "Alpha: one set a look is bought as booster packs - its cards instead"),
			string.Join(" | ", slotTight.Steps.Concat(slotBoth.Steps).Select(static s => $"{s.Game} pack={s.IsPack}x{s.Packs}@{s.Cost}")) + " / " + string.Join("; ", slotTight.Skipped));

		// 4. Buying off (or crafting off, the market blocked): a pack it bought is opened all the same - never while paused,
		// never for a game put on the never-open list (let go, shut), and past 2 days never a newer pack of its game.
		async Task<(List<ulong> Opened, GamerFarm.Modules.CardBuyer Buyer, GamerFarm.Modules.CardBuyer.Result Look)> StoppedOpen(GamerFarm.Config.BotConfig cfg,
			GamerFarm.Modules.BuyLedger.Entry entry, List<string> held, bool buyOn = false) {
			var bot = new GamerFarm.Core.Bot("bpoff-" + Guid.NewGuid().ToString("N")[..8], cfg);

			if (buyOn) {
				GamerFarm.Core.Switches.Set(bot, GamerFarm.Core.Switches.Buy, true);
			}

			var buyer = new GamerFarm.Modules.CardBuyer(bot, new ProofMarket(new FakeCardMarket()) { Assets = new() { [fiveHash] = held } }, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
			List<ulong> opened = [];
			buyer.Unpack = (pack, _) => {
				opened.Add(pack.AssetId);
				return Task.FromResult((true, new List<string> { "600-Card 2" }, (string?) null));
			};
			buyer.Ledger.Add(entry);
			var look = await buyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			await bot.DisposeAsync();
			return (opened, buyer, look);
		}

		var offOpen = await StoppedOpen(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true },
			new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "f1", Before: ["70"], Pack: true), ["70", "82"]);
		var craftOff = await StoppedOpen(new GamerFarm.Config.BotConfig { CraftBadges = false, BuyBooster = true },
			new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "f2", Before: ["70"], Pack: true), ["70", "82"], buyOn: true);
		var pausedOpen = await StoppedOpen(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, StartPaused = true },
			new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "f3", Before: ["70"], Pack: true), ["70", "82"]);
		var neverOpen = await StoppedOpen(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true, BoosterNeverOpen = [600] },
			new(DateTime.UtcNow.AddHours(-1), 10, 20, 600, fiveHash, Key: "f4", Before: ["70"], Pack: true), ["70", "82"]);
		var lateOpen = await StoppedOpen(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyBooster = true },
			new(DateTime.UtcNow.AddDays(-3), 10, 20, 600, fiveHash, Key: "f5", Before: ["70"], Pack: true), ["70", "85"]);
		Check("review: buying off - the pack it bought is still opened (its new copy, never the old one); crafting off too",
			offOpen.Opened.SequenceEqual([82ul]) && offOpen.Buyer.Ledger.All.Single() is { Opened: true, Asset: "82" } && (offOpen.Look.Problem == "buying cards is off")
			&& craftOff.Opened.SequenceEqual([82ul]) && craftOff.Buyer.Ledger.All.Single() is { Opened: true } && craftOff.Look.Problem.StartsWith("\"Craft badges from card sets\" is off", StringComparison.Ordinal),
			$"{string.Join(",", offOpen.Opened)} / {offOpen.Look.Problem} / {string.Join(",", craftOff.Opened)} / {craftOff.Look.Problem}");
		Check("review: paused - nothing opened; a game on the never-open list - let go, shut; 3 days on - a newer pack of its game is never taken for it (given up)",
			(pausedOpen.Opened.Count == 0) && pausedOpen.Buyer.Ledger.All.Single() is { Opened: false }
			&& (neverOpen.Opened.Count == 0) && neverOpen.Buyer.Ledger.All.Single() is { Opened: true, Asset: null }
			&& (lateOpen.Opened.Count == 0) && lateOpen.Buyer.Ledger.All.Single() is { Opened: true, Asset: null },
			$"{string.Join(",", pausedOpen.Opened)} / {string.Join(",", neverOpen.Opened)} / {string.Join(",", lateOpen.Opened)}");
		string buyerSrc = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Modules", "CardBuyer.cs")).Replace("\r\n", "\n");
		Check("review: the buying loop opens bought packs while buying is off or outside its day's gate allows - beside the sweep, under the look's lock",
			buyerSrc.Contains("\t\t\t\t\t|| Ledger.All.Any(static e => e is { Pack: true, Pending: false, Opened: false })) {", StringComparison.Ordinal)
			&& buyerSrc.Contains("await SweepLockedAsync(ct, resume: false).ConfigureAwait(false);\n\t\t\t\t\t\t\t\tawait OpenPacksStoppedAsync(ct).ConfigureAwait(false);", StringComparison.Ordinal));
		await nullBot.DisposeAsync();
		await mixBot.DisposeAsync();
		await unsureBot.DisposeAsync();
	} finally {
		await bpBot.DisposeAsync();
		GamerFarm.Log.Suppressed = wasSuppressed;
		GamerFarm.Modules.BuyLedger.ForgetLoaded();
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		TestTemp.Gone(bpRoot);
	}
}

// ── 1.9.0 add-on fixes: held files, removing without the list, the comment gate, restores, older lists, count writes, the
// 1.8.x move, the 1.8.x constructor, the console, plugin page buttons ──
internal static async Task Block293Async() {
	string fxRealRoot = GamerFarm.Config.ConfigStore.Root;
	string fxRoot = Path.Combine(Path.GetTempPath(), "nf-addonfix-" + Guid.NewGuid().ToString("N"));
	Directory.CreateDirectory(Path.Combine(fxRoot, "config", "state"));
	GamerFarm.Config.ConfigStore.UseRoot(fxRoot);
	GamerFarm.Config.GlobalConfig fxWasLive = GamerFarm.Config.Live.Global;
	HttpClient fxWasHttp = GamerFarm.Plugins.Addons.Http;
	string fxWasKey = GamerFarm.Plugins.Addons.Key;
	var fxMgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });

	try {
		GamerFarm.Plugins.Comments.Forget();
		GamerFarm.Plugins.PluginHost.ForgetMapped();
		GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig { WebEnabled = false, PluginsEnabled = true };
		// GitHub, as the checks have it: not there. Nothing here may need it.
		GamerFarm.Plugins.Addons.Http = new HttpClient(new FakePing((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound))));
		using var fxKey = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
		GamerFarm.Plugins.Addons.Key = Convert.ToBase64String(fxKey.ExportSubjectPublicKeyInfo());
		string FxSign(byte[] data) => Convert.ToBase64String(fxKey.SignData(data, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
		string FxSha(byte[] data) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data));
		byte[] FxIndex(string version, string sha, long serial = 0) => System.Text.Encoding.UTF8.GetBytes(
			"{ " + (serial > 0 ? $"\"serial\": {serial}, " : "") + "\"addons\": [ { \"id\": \"demo\", \"name\": \"Demo\", \"plugin\": \"Demo\", \"description\": { \"en\": \"A demo.\" }, "
			+ $"\"version\": \"{version}\", \"minAppVersion\": \"1.0.0\", \"file\": \"gamerfarm.demo.dll\", "
			+ $"\"url\": \"https://github.com/VisaHolder/gamerfarm/releases/download/v1.9.0/gamerfarm.demo.dll\", \"sha256\": \"{sha}\" }} ] }}");
		IReadOnlyList<GamerFarm.Plugins.AddonEntry> FxList(string version, string sha) {
			byte[] json = FxIndex(version, sha);
			return GamerFarm.Plugins.Addons.Parse(json, FxSign(json), GamerFarm.Plugins.Addons.Key, out _)!;
		}
		string plugDir = GamerFarm.Plugins.PluginHost.Folder;
		Directory.CreateDirectory(plugDir);
		string demo = Path.Combine(plugDir, "gamerfarm.demo.dll");
		string realAddon = typeof(GamerFarm.Addons.Rep4Rep.Rep4RepAddon).Assembly.Location;   // a real add-on DLL, its own version
		string repoRoot = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
		string Src(params string[] parts) => File.ReadAllText(Path.Combine([repoRoot, .. parts])).Replace("\r\n", "\n");

		// ── 1. a switched-off or failed plugin's file is held as much as a started one's ──
		byte[] v1 = System.Text.Encoding.UTF8.GetBytes("demo add-on v1 " + Guid.NewGuid());
		var l1 = FxList("1.2.0", FxSha(v1));
		File.WriteAllBytes(demo, [9]);
		GamerFarm.Plugins.PluginHost.MarkMapped("gamerfarm.demo.dll");   // loaded into a context, no plugin started (switched off, or OnLoadAsync threw)
		bool noneStarted = GamerFarm.Plugins.PluginHost.Running.Count == 0;
		var heldInstall = await GamerFarm.Plugins.Addons.InstallFromAsync(l1, "demo", (_, _) => Task.FromResult(v1), CancellationToken.None);
		Check("add-on held: a DLL loaded but not started counts as loaded - the update goes in beside it as .new, the held file untouched",
			noneStarted && GamerFarm.Plugins.PluginHost.IsLoaded("gamerfarm.demo.dll") && heldInstall.Ok
			&& File.ReadAllBytes(demo).SequenceEqual(new byte[] { 9 }) && File.ReadAllBytes(demo + ".new").SequenceEqual(v1), heldInstall.Message.ToEnglish());
		var heldRemove = GamerFarm.Plugins.Addons.Uninstall(l1, "demo");
		Check("add-on held: taking it out leaves a .remove for the next start instead of a refused delete",
			File.Exists(demo) && File.Exists(demo + ".remove") && !File.Exists(demo + ".new") && heldRemove.ToEnglish().Contains("when gamer.farm restarts", StringComparison.Ordinal), heldRemove.ToEnglish());
		GamerFarm.Plugins.PluginHost.SettlePending(plugDir);
		GamerFarm.Plugins.PluginHost.ForgetMapped();
		Check("add-on held: and at the next start it's gone", !File.Exists(demo) && !File.Exists(demo + ".remove"));
		string hostSrc = Src("src", "GamerFarm", "Plugins", "PluginHost.cs");
		int loadAt = hostSrc.IndexOf("context.LoadOwn(Path.GetFullPath(file));", StringComparison.Ordinal);
		int markAt = hostSrc.IndexOf("MarkMapped(Path.GetFileName(file));", StringComparison.Ordinal);
		int typesAt = hostSrc.IndexOf("foreach (Type type in assembly.GetTypes())", StringComparison.Ordinal);
		Check("add-on held: every DLL is marked held straight after it's loaded - before its types are looked at, a plugin's switch or its OnLoadAsync",
			(loadAt > 0) && (markAt > loadAt) && (typesAt > markAt));

		if (OperatingSystem.IsWindows()) {
			// Held by something else entirely (not marked): Windows refuses the delete and the replace - both wait for a restart.
			File.WriteAllBytes(demo, [7]);
			GamerFarm.Core.Said heldBy;
			(bool Ok, GamerFarm.Core.Said Message) heldByInstall;
			using (var hold = new FileStream(demo, FileMode.Open, FileAccess.Read, FileShare.Read)) {
				heldBy = GamerFarm.Plugins.Addons.Uninstall(l1, "demo");
				File.Delete(demo + ".remove");
				heldByInstall = await GamerFarm.Plugins.Addons.InstallFromAsync(l1, "demo", (_, _) => Task.FromResult(v1), CancellationToken.None);
			}
			Check("add-on held (Windows): a file the app didn't know was held - a refused delete becomes a .remove, a refused replace a .new",
				heldBy.ToEnglish().Contains("when gamer.farm restarts", StringComparison.Ordinal) && heldByInstall.Ok && File.ReadAllBytes(demo + ".new").SequenceEqual(v1)
				&& File.ReadAllBytes(demo).SequenceEqual(new byte[] { 7 }), heldBy.ToEnglish() + " / " + heldByInstall.Message.ToEnglish());
			File.Delete(demo + ".new");
			File.Delete(demo);
		}

		// ── 5. older lists and older versions are refused ──
		byte[] s5 = FxIndex("1.2.0", FxSha(v1), serial: 5);
		var took5 = GamerFarm.Plugins.Addons.Take(s5, FxSign(s5));
		byte[] s4 = FxIndex("1.3.0", FxSha(v1), serial: 4);
		var took4 = GamerFarm.Plugins.Addons.Take(s4, FxSign(s4));
		byte[] s0 = FxIndex("1.3.0", FxSha(v1));
		var took0 = GamerFarm.Plugins.Addons.Take(s0, FxSign(s0));
		var took5Again = GamerFarm.Plugins.Addons.Take(s5, FxSign(s5));
		Check("add-on list: the highest serial is remembered - an older list (4, or none at all) is refused, the same one again is fine",
			(took5.List?.Count == 1) && (GamerFarm.Plugins.Addons.SeenSerial() == 5) && (took4.List == null) && took4.Why.ToEnglish().Contains("older than one", StringComparison.Ordinal)
			&& (took0.List == null) && (took5Again.List?.Count == 1) && (GamerFarm.Plugins.Addons.SeenSerial() == 5), took4.Why.ToEnglish());
		byte[] s6 = FxIndex("1.2.0", FxSha(v1), serial: 6);
		GamerFarm.Plugins.Addons.Take(s6, FxSign(s6));
		Check("add-on list: a newer list is taken and kept on disk, signature and all - and read back only if it still verifies",
			(GamerFarm.Plugins.Addons.SeenSerial() == 6) && (GamerFarm.Plugins.Addons.Kept()?.Count == 1) && File.ReadAllBytes(GamerFarm.Plugins.Addons.KeptPath).SequenceEqual(s6));
		Check("add-on versions: 1.0.0 is 1.0.0.0, 0.9.0 is older than 1.0.0, nothing installed is never older",
			!GamerFarm.Plugins.Addons.Older("1.0.0", "1.0.0.0") && GamerFarm.Plugins.Addons.Older("0.9.0", "1.0.0") && !GamerFarm.Plugins.Addons.Older("1.2.0", null) && !GamerFarm.Plugins.Addons.Older("1.2.0", "1.0.0"));
		File.Copy(realAddon, demo, true);
		int fxDownloads = 0;
		byte[] older = System.Text.Encoding.UTF8.GetBytes("demo add-on 0.9 " + Guid.NewGuid());
		var downgrade = await GamerFarm.Plugins.Addons.InstallFromAsync(FxList("0.9.0", FxSha(older)), "demo", (_, _) => { fxDownloads++; return Task.FromResult(older); }, CancellationToken.None);
		Check("add-on install: never an older version over the one installed (its file says the add-on's own version) - nothing downloaded, nothing changed",
			(GamerFarm.Plugins.Addons.VersionOnDisk(demo) == typeof(GamerFarm.Addons.Rep4Rep.Rep4RepAddon).Assembly.GetName().Version!.ToString(3)) && !downgrade.Ok && (fxDownloads == 0)
			&& downgrade.Message.ToEnglish().Contains("offers the older 0.9.0", StringComparison.Ordinal) && File.ReadAllBytes(demo).SequenceEqual(File.ReadAllBytes(realAddon)), downgrade.Message.ToEnglish());
		var upgrade = await GamerFarm.Plugins.Addons.InstallFromAsync(l1, "demo", (_, _) => Task.FromResult(v1), CancellationToken.None);
		Check("add-on install: a newer one goes in over it", upgrade.Ok && File.ReadAllBytes(demo).SequenceEqual(v1), upgrade.Message.ToEnglish());
		byte[] shipped = File.ReadAllBytes(Path.Combine(repoRoot, "addons", "addons.json"));
		string shippedSig = File.ReadAllText(Path.Combine(repoRoot, "addons", "addons.json.sig"));
		var shippedList = GamerFarm.Plugins.Addons.Parse(shipped, shippedSig, GamerFarm.Plugins.Addons.PublicKey, out GamerFarm.Core.Said shippedWhy, out long shippedSerial);
		Check("add-on list: the one in the repository verifies with the built-in key, and has a serial",
			(shippedList?.Count >= 1) && (shippedSerial >= 1), shippedWhy.ToEnglish());
		Check("add-on list: the release step raises the serial before it signs", Src("tools", "addons-index.py").Contains("serial = int(data.get(\"serial\", 0)) + 1", StringComparison.Ordinal)
			&& (Src("tools", "package-release.ps1").IndexOf("addons-index.py", StringComparison.Ordinal) < Src("tools", "package-release.ps1").IndexOf("sign $AddonKey", StringComparison.Ordinal)));

		// ── 1. an official add-on that is switched off isn't loaded at all ──
		File.Copy(realAddon, demo, true);
		GamerFarm.Config.Live.Global.DisabledPlugins = ["Demo"];
		var offEntry = GamerFarm.Plugins.Addons.SwitchedOff("gamerfarm.demo.dll");
		await GamerFarm.Plugins.PluginHost.LoadAllAsync(fxMgr, CancellationToken.None);
		var seenOff = GamerFarm.Plugins.PluginHost.Discovered.FirstOrDefault(static p => p.File == "gamerfarm.demo.dll");
		Check("add-on off: switched off, it's known by the kept signed list and never loaded - listed as off, its file free to update or remove",
			(offEntry?.Plugin == "Demo") && (seenOff.Name == "Demo") && (seenOff.Version == typeof(GamerFarm.Addons.Rep4Rep.Rep4RepAddon).Assembly.GetName().Version!.ToString(3)) && !seenOff.Enabled
			&& !GamerFarm.Plugins.PluginHost.IsLoaded("gamerfarm.demo.dll") && (GamerFarm.Plugins.PluginHost.Running.Count == 0), $"{seenOff}");
		GamerFarm.Config.Live.Global.DisabledPlugins = [];
		Check("add-on off: switched on, the list doesn't keep it from loading", GamerFarm.Plugins.Addons.SwitchedOff("gamerfarm.demo.dll") == null);

		// ── 2. taking one out needs no fresh list ──
		var byKept = GamerFarm.Plugins.Addons.Uninstall(null, "demo");
		Check("add-on remove: no list from GitHub - the last list kept here names the file", !File.Exists(demo) && byKept.ToEnglish().Contains("Demo is removed", StringComparison.Ordinal), byKept.ToEnglish());
		File.Delete(GamerFarm.Plugins.Addons.KeptPath);
		File.WriteAllBytes(demo, [1]);
		var byName = GamerFarm.Plugins.Addons.Uninstall(null, "demo");
		File.WriteAllBytes(Path.Combine(plugDir, "mine.dll"), [1]);
		var byFile = GamerFarm.Plugins.Addons.Uninstall(null, "mine.dll");
		var notPath = GamerFarm.Plugins.Addons.Uninstall(null, "../gamerfarm.demo");
		var noneThere = GamerFarm.Plugins.Addons.Uninstall(null, "nothing");
		Check("add-on remove: no list at all - by its name (gamerfarm.<name>.dll) or its file name, never a path",
			!File.Exists(demo) && !File.Exists(Path.Combine(plugDir, "mine.dll")) && byName.ToEnglish().Contains("is removed", StringComparison.Ordinal)
			&& byFile.ToEnglish().Contains("is removed", StringComparison.Ordinal) && notPath.ToEnglish().Contains("no add-on called", StringComparison.Ordinal)
			&& noneThere.ToEnglish().Contains("no add-on called 'nothing'", StringComparison.Ordinal), $"{byName.ToEnglish()} / {byFile.ToEnglish()} / {notPath.ToEnglish()}");
		File.WriteAllBytes(demo, [1]);
		string removedHere = await GamerFarm.Commands.RunAtThisPcAsync(fxMgr, "addons remove demo");
		Check("add-on remove: 'addons remove' at this PC with GitHub not answering still takes it out", !File.Exists(demo) && removedHere.Contains("is removed", StringComparison.Ordinal), removedHere);

		// ── 9. the console: the same rule as the Plugins page ──
		string fromPhone = await GamerFarm.Commands.RunLoggedAsync(fxMgr, "addons remove nothing-here", "checks");
		string signedIn = await GamerFarm.Commands.RunSignedInAsync(fxMgr, "addons remove nothing-here", "checks");
		Check("add-on console: refused from elsewhere, but the Console of a dashboard signed in with its password may (as its Plugins page may)",
			fromPhone.Contains("only at this PC", StringComparison.Ordinal) && !signedIn.Contains("only at this PC", StringComparison.Ordinal)
			&& signedIn.Contains("no add-on called 'nothing-here'", StringComparison.Ordinal), signedIn);
		string webSrc = Src("src", "GamerFarm", "Web", "WebHost.cs");
		Check("add-on console: the dashboard's Console runs signed-in lines that way when a password is set",
			webSrc.Contains(": MayInstallAddons(ctx)\n\t\t\t\t\t? await Commands.RunSignedInAsync(_mgr, body.Line, \"dashboard from another device\")", StringComparison.Ordinal));

		// ── plugin page buttons: only the plugin's own commands ──
		var bHost = new GamerFarm.Plugins.Host(fxMgr, "buttons");
		bHost.AddCommand("tally", "<account>", "count", static _ => Task.FromResult("counted"));
		Check("plugin buttons: only the plugin's own verbs - 'tally reset' yes; 'set', 'send', 'remove', another plugin's, nothing - no",
			GamerFarm.Plugins.PluginHost.IsOwnCommand(bHost, "tally reset farm1") && GamerFarm.Plugins.PluginHost.IsOwnCommand(bHost, "/TALLY")
			&& !GamerFarm.Plugins.PluginHost.IsOwnCommand(bHost, "set WebPassword x") && !GamerFarm.Plugins.PluginHost.IsOwnCommand(bHost, "send all")
			&& !GamerFarm.Plugins.PluginHost.IsOwnCommand(bHost, "remove main") && !GamerFarm.Plugins.PluginHost.IsOwnCommand(bHost, "rep4rep on all")
			&& !GamerFarm.Plugins.PluginHost.IsOwnCommand(bHost, "") && !GamerFarm.Plugins.PluginHost.IsOwnCommand(bHost, null));
		Check("plugin buttons: the page presses through /api/plugins/press, which refuses any other line",
			webSrc.Contains("if (!Plugins.PluginHost.OwnsCommand(body.Plugin, body.Line)) {", StringComparison.Ordinal)
			&& Src("src", "GamerFarm", "wwwroot", "app.js").Contains("post('/api/plugins/press', { Plugin: ppPlugin, Line: cmd })", StringComparison.Ordinal)
			&& !Src("src", "GamerFarm", "wwwroot", "app.js").Contains("post('/api/command', { Line: cmd })", StringComparison.Ordinal));

		// ── Telegram's and Discord's /help list the add-ons' commands ──
		var fxHosts = (List<GamerFarm.Plugins.Host>) typeof(GamerFarm.Plugins.PluginHost).GetField("Hosts", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
		fxHosts.Add(bHost);
		string tgHelp, dcHelp;
		try {
			tgHelp = (string) typeof(GamerFarm.Core.Notifier).GetMethod("HelpHtml", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
			dcHelp = (string) typeof(GamerFarm.Core.Notifier).GetMethod("HelpMarkdown", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
		} finally {
			fxHosts.Remove(bHost);
		}
		Check("/help: Telegram and Discord list the commands add-ons added", tgHelp.Contains("/tally &lt;account&gt;", StringComparison.Ordinal)
			&& dcHelp.Contains("`tally <account>`", StringComparison.Ordinal) && tgHelp.Contains("<b>Add-ons:</b>", StringComparison.Ordinal), tgHelp[^Math.Min(200, tgHelp.Length)..]);

		// ── 3. the human-mode gate follows the account object ──
		GamerFarm.Core.Bot FxBot(string name, bool human) {
			var b = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig { LegitMode = human });
			typeof(GamerFarm.Core.Bot).GetProperty("State")!.SetValue(b, GamerFarm.Core.BotState.Online);
			return b;
		}
		GamerFarm.Core.Bot g1 = FxBot("g-swap", human: true);
		var gShut = GamerFarm.Plugins.Comments.Check(g1);
		GamerFarm.Core.Bot g2 = FxBot("g-swap", human: false);   // the same name, a new object: a backup restored, or removed and added again
		var gOpen = GamerFarm.Plugins.Comments.Check(g2);
		GamerFarm.Core.Bot g3 = FxBot("g-swap", human: true);
		var gShutAgain = GamerFarm.Plugins.Comments.Check(g3);
		Check("plugin comment: a replaced account gets a gate of its own - not stuck on the old one's, and human mode's checks not skipped by it",
			!gShut.Allowed && gOpen.Allowed && !gShutAgain.Allowed && ReferenceEquals(GamerFarm.Plugins.Comments.Of("g-swap").HumanFor, g3), $"{gShut.Reason} / {gOpen.Reason} / {gShutAgain.Reason}");
		g3.Cfg.LegitMode = false;
		var gOff = GamerFarm.Plugins.Comments.Check(g3);
		g3.Cfg.LegitMode = true;
		var gOn = GamerFarm.Plugins.Comments.Check(g3);
		Check("plugin comment: and when its human mode is switched, the gate is made again", gOff.Allowed && !gOn.Allowed && GamerFarm.Plugins.Comments.Of("g-swap").HumanLegit);

		// ── 6. a count that couldn't be written stops comments until it can be ──
		GamerFarm.Core.Bot wBot = FxBot("w-fail", human: false);
		Directory.CreateDirectory(GamerFarm.Plugins.Comments.PathFor("w-fail"));   // a folder where the file goes: every write fails
		GamerFarm.Plugins.Comments.Count("w-fail", DateTime.UtcNow.AddMinutes(-10));
		var unsaved = GamerFarm.Plugins.Comments.Check(wBot);
		Directory.Delete(GamerFarm.Plugins.Comments.PathFor("w-fail"));
		var savedAgain = GamerFarm.Plugins.Comments.Check(wBot);
		GamerFarm.Plugins.Comments.Forget();
		Check("plugin comment: a count that couldn't be saved stops the account's comments - and once it saves (at the next look), they go on, the count on disk",
			!unsaved.Allowed && unsaved.Reason.Contains("can't save", StringComparison.Ordinal) && savedAgain.Allowed
			&& (GamerFarm.Plugins.Comments.Window("w-fail").Count == 1), $"{unsaved.Reason} / {savedAgain.Reason}");

		// ── 4. a restore: comment counts and plugin settings are read again ──
		GamerFarm.Plugins.Comments.Count("r-acc", DateTime.UtcNow.AddMinutes(-5));
		long[] restoredPosts = [.. Enumerable.Range(0, 25).Select(static i => DateTime.UtcNow.AddHours(-20).AddMinutes(i).Ticks)];
		File.WriteAllText(GamerFarm.Plugins.Comments.PathFor("r-acc"), System.Text.Json.JsonSerializer.Serialize(new { Posts = restoredPosts }));
		int before = GamerFarm.Plugins.Comments.Window("r-acc").Count;
		GamerFarm.Plugins.Comments.Forget();
		Check("restore: the comment counts are read again - the restored file's 25, not the 1 in memory", (before == 1) && (GamerFarm.Plugins.Comments.Window("r-acc").Count == 25));
		var rHost = new GamerFarm.Plugins.Host(fxMgr, "restore-test");
		rHost.AddSetting(new GamerFarm.Plugins.PluginSetting("Every", "Every", "", GamerFarm.Plugins.PluginSettingKind.Int, "5"));
		rHost.SetValue("Every", "10");
		string rFile = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "plugins", "restore-test.settings.json");
		File.WriteAllText(rFile, """{ "Every": "30", "Other": "kept" }""");   // what the backup put back
		string stale = rHost.Setting("Every");
		rHost.ForgetValues();
		string fresh = rHost.Setting("Every");
		rHost.SetValue("Every", "40");
		Check("restore: a plugin's settings are read again - the restored values win, and the next change doesn't save the old ones over them",
			(stale == "10") && (fresh == "30") && File.ReadAllText(rFile).Contains("\"Other\":\"kept\"", StringComparison.Ordinal), File.ReadAllText(rFile));
		GamerFarm.Plugins.PluginHost.ReloadSettings();   // nothing loaded here: a no-op that doesn't throw
		string backupSrc = Src("src", "GamerFarm", "Core", "Backup.cs");
		Check("restore: both ways out of a restore forget the comment counts and re-read every plugin's settings",
			(backupSrc.Split("Plugins.Comments.Forget();").Length == 3) && (backupSrc.Split("Plugins.PluginHost.ReloadSettings();").Length == 3));

		// ── 7. the 1.8.x move: an account moved while the global part failed isn't switched off for good ──
		string r4rFile = GamerFarm.Config.ConfigStore.Rep4RepSettingsFile;
		File.Delete(r4rFile);
		Directory.CreateDirectory(r4rFile);   // the add-on's settings file can't be written this start
		const string oldGlobal = """{ "Rep4RepEnabled": true, "Rep4RepAutoAddProfiles": false }""";
		bool globalFirst = GamerFarm.Config.ConfigStore.MigrateRep4RepGlobal(new GamerFarm.Config.GlobalConfig(), oldGlobal);
		Directory.Delete(r4rFile);
		bool accountMoved = GamerFarm.Config.ConfigStore.MigrateRep4RepAccount("late", """{ "Rep4Rep": true, "Rep4RepDailyCap": 4 }""");
		Dictionary<string, string> R4r() => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(r4rFile))!;
		var mid = R4r();
		Check("1.8.x move: the global part failed, the account's moved - its on/off kept to settle, not written as off",
			!globalFirst && accountMoved && !mid.ContainsKey("late:On") && (mid.GetValueOrDefault("late:" + GamerFarm.Config.ConfigStore.PendingOnKey) == "true") && (mid["late:DailyCap"] == "4"),
			string.Join(", ", mid.Select(static kv => $"{kv.Key}={kv.Value}")));
		bool globalLater = GamerFarm.Config.ConfigStore.MigrateRep4RepGlobal(new GamerFarm.Config.GlobalConfig(), oldGlobal);
		var after = R4r();
		Check("1.8.x move: the global part going through later settles it - on, as it was in 1.8.x",
			globalLater && (after.GetValueOrDefault("late:On") == "true") && !after.ContainsKey("late:" + GamerFarm.Config.ConfigStore.PendingOnKey) && (after["AutoAddProfiles"] == "false"),
			string.Join(", ", after.Select(static kv => $"{kv.Key}={kv.Value}")));
		bool afterwards = GamerFarm.Config.ConfigStore.MigrateRep4RepAccount("quietone", """{ "Rep4Rep": false }""");
		Check("1.8.x move: an account after that is moved straight away", afterwards && (R4r().GetValueOrDefault("quietone:On") == "false"));

		// ── 8. a plugin built for 1.8.x still finds the six-value PluginSetting constructor ──
		var six = typeof(GamerFarm.Plugins.PluginSetting).GetConstructor([typeof(string), typeof(string), typeof(string), typeof(GamerFarm.Plugins.PluginSettingKind), typeof(string), typeof(IReadOnlyList<string>)]);
		var madeSix = (GamerFarm.Plugins.PluginSetting?) six?.Invoke(["n", "l", "h", GamerFarm.Plugins.PluginSettingKind.Int, "3", null]);
		var deconstructSix = typeof(GamerFarm.Plugins.PluginSetting).GetMethods().FirstOrDefault(static m => (m.Name == "Deconstruct") && (m.GetParameters().Length == 6));
		Check("plugin API: PluginSetting's 1.8.x six-value constructor (and deconstruction) is still there - not per account",
			madeSix is { Name: "n", Kind: GamerFarm.Plugins.PluginSettingKind.Int, Default: "3", PerAccount: false } && (deconstructSix != null));

		// ── leftovers ──
		Check("reports: the attention lines no longer take an unused rep4rep flag",
			typeof(GamerFarm.Core.ReportCard).GetMethod("Attention", BindingFlags.NonPublic | BindingFlags.Static)!.GetParameters().Select(static p => p.Name).SequenceEqual(["bots", "newBan", "nowUtc"]));
		FieldInfo asked = typeof(GamerFarm.Plugins.Comments).GetField("_pluginComments", BindingFlags.NonPublic | BindingFlags.Static)!;
		bool wasAsked = (bool) asked.GetValue(null)!;
		asked.SetValue(null, false);
		try {
			foreach (string f in Directory.GetFiles(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state"), "comments-*.json")) {
				File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-8));
			}
			GamerFarm.Plugins.Comments.Forget();
			bool oldOnly = GamerFarm.Plugins.Comments.InUse;
			File.SetLastWriteTimeUtc(GamerFarm.Plugins.Comments.PathFor("r-acc"), DateTime.UtcNow.AddDays(-2));
			GamerFarm.Plugins.Comments.Forget();
			bool recent = GamerFarm.Plugins.Comments.InUse;
			File.SetLastWriteTimeUtc(GamerFarm.Plugins.Comments.PathFor("r-acc"), DateTime.UtcNow.AddDays(-8));
			GamerFarm.Plugins.Comments.Forget();
			GamerFarm.Plugins.Comments.PluginComments();
			bool asking = GamerFarm.Plugins.Comments.InUse;
			Check("comments in use: a plugin that comments, or a comment in the last 7 days - not an old count file left behind",
				!oldOnly && recent && asking);
		} finally {
			asked.SetValue(null, wasAsked);
		}
	} finally {
		await fxMgr.DisposeAsync();
		GamerFarm.Plugins.Addons.Http = fxWasHttp;
		GamerFarm.Plugins.Addons.Key = fxWasKey;
		GamerFarm.Plugins.PluginHost.ForgetMapped();
		GamerFarm.Config.Live.Global = fxWasLive;
		GamerFarm.Plugins.Comments.Forget();
		GamerFarm.Config.ConfigStore.UseRoot(fxRealRoot);
		TestTemp.Gone(fxRoot);
	}
}

// SETTINGSCOUNT
// Last of all: nothing the checks made is left in the temp folder.
// ── 2.0.1: the names from before - read where they are, moved over, and old plugins still loading ─────────────────────
internal static void Block294() {
	string realRoot = GamerFarm.Config.ConfigStore.Root;
	GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
	bool wasSuppressed = GamerFarm.Log.Suppressed;
	GamerFarm.Log.Suppressed = true;
	string onRoot = Path.Combine(TestTemp.Folder, "old-names-" + Guid.NewGuid().ToString("N")[..6]);
	string onRoot2 = onRoot + "-acct";

	try {
		// The environment variables: the old name read when the new one isn't set, the new one winning when both are.
		Environment.SetEnvironmentVariable("GAMERFARM_OLDNAME_CHECK", null);
		Environment.SetEnvironmentVariable("NOCATFARM_OLDNAME_CHECK", "from before");
		Check("old names: an environment variable from before 2.0.1 is still read", GamerFarm.Core.OldNames.Env("GAMERFARM_OLDNAME_CHECK") == "from before");
		Environment.SetEnvironmentVariable("GAMERFARM_OLDNAME_CHECK", "new");
		Check("old names: ...and GAMERFARM_ wins when both are set", GamerFarm.Core.OldNames.Env("GAMERFARM_OLDNAME_CHECK") == "new");
		Environment.SetEnvironmentVariable("GAMERFARM_OLDNAME_CHECK", null);
		Environment.SetEnvironmentVariable("NOCATFARM_OLDNAME_CHECK", null);
		Check("old names: neither set is nothing", GamerFarm.Core.OldNames.Env("GAMERFARM_OLDNAME_CHECK") == null);
		Check("old names: every GAMERFARM_ variable the app reads goes through the fallback",
			!Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm"), "*.cs", SearchOption.AllDirectories)
				.Any(static f => File.ReadAllText(f).Contains("GetEnvironmentVariable(\"GAMERFARM_", StringComparison.Ordinal)));

		// The settings file.
		GamerFarm.Config.ConfigStore.UseRoot(onRoot);
		string cfgDir = GamerFarm.Config.ConfigStore.ConfigDir;
		string oldFile = Path.Combine(cfgDir, "nocatFarm.json"), newFile = Path.Combine(cfgDir, "gamerFarm.json");
		File.WriteAllText(oldFile, """{ "WebPort": 7299, "StatusEveryMinutes": 9 }""");
		Check("old names: settings under the name from before are read where they are (an update still on trial)",
			(Path.GetFileName(GamerFarm.Config.ConfigStore.GlobalPath) == "nocatFarm.json") && (GamerFarm.Config.ConfigStore.LoadGlobal().StatusEveryMinutes == 9));
		GamerFarm.Config.ConfigStore.TakeOldSettings();
		Check("old names: ...then take the new name, nothing lost", File.Exists(newFile) && !File.Exists(oldFile)
			&& (Path.GetFileName(GamerFarm.Config.ConfigStore.GlobalPath) == "gamerFarm.json") && (GamerFarm.Config.ConfigStore.LoadGlobal().StatusEveryMinutes == 9));
		GamerFarm.Config.ConfigStore.LeaveForOlder();
		Check("going back before 2.0.1: the version before finds its settings under its own name", File.Exists(oldFile) && File.Exists(newFile)
			&& (File.ReadAllText(oldFile) == File.ReadAllText(newFile)));
		File.WriteAllText(oldFile, """{ "WebPort": 7299, "StatusEveryMinutes": 4 }""");
		File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddMinutes(2));
		Check("coming forward again: what the version before wrote last is what's read", GamerFarm.Config.ConfigStore.LoadGlobal().StatusEveryMinutes == 4);
		GamerFarm.Config.ConfigStore.TakeOldSettings();
		Check("coming forward again: ...and it's kept, under the new name", !File.Exists(oldFile) && (GamerFarm.Config.ConfigStore.LoadGlobal().StatusEveryMinutes == 4));
		File.WriteAllText(oldFile, """{ "WebPort": 7299, "StatusEveryMinutes": 6 }""");
		File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddHours(-1));
		GamerFarm.Config.ConfigStore.TakeOldSettings();
		Check("both there, the new one newer: the old one goes, the new one stays", !File.Exists(oldFile) && (GamerFarm.Config.ConfigStore.LoadGlobal().StatusEveryMinutes == 4));
		Check("account names: gamerFarm and the name from before are both the settings, never an account",
			!GamerFarm.Config.ConfigStore.IsValidBotName("gamerFarm") && !GamerFarm.Config.ConfigStore.IsValidBotName("nocatFarm")
			&& GamerFarm.Config.ConfigStore.IsValidBotName("gamer") && !GamerFarm.Config.ConfigStore.BotNames().Contains("gamerFarm"));

		// Somebody called an account gamerFarm before 2.0.1: the settings stay under the old name, and are still the ones read.
		GamerFarm.Config.ConfigStore.UseRoot(onRoot2);
		string old2 = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "nocatFarm.json"), acct2 = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "gamerFarm.json");
		File.WriteAllText(old2, """{ "WebPort": 7298, "StatusEveryMinutes": 5 }""");
		File.WriteAllText(acct2, """{ "SteamLogin": "someone", "Enabled": false }""");
		GamerFarm.Config.ConfigStore.TakeOldSettings();
		Check("an account called gamerFarm from before: the settings keep their old name and are the ones read",
			File.Exists(old2) && File.Exists(acct2) && File.ReadAllText(acct2).Contains("someone", StringComparison.Ordinal)
			&& (Path.GetFileName(GamerFarm.Config.ConfigStore.GlobalPath) == "nocatFarm.json") && (GamerFarm.Config.ConfigStore.LoadGlobal().StatusEveryMinutes == 5));
		GamerFarm.Config.ConfigStore.UseRoot(onRoot);

		// The days' logs.
		string logDir = Path.Combine(onRoot, "logs");
		Directory.CreateDirectory(logDir);
		File.WriteAllText(Path.Combine(logDir, "nocatFarm-2026-11-01.log"), "a day before\n");
		File.WriteAllText(Path.Combine(logDir, "nocatFarm-2026-11-02.log"), "before the update\n");
		File.WriteAllText(Path.Combine(logDir, "gamerFarm-2026-11-02.log"), "after it\n");
		GamerFarm.Log.TakeOldFiles(logDir);
		Check("old names: the days' logs take the new name; the day with both is one file, the old lines first",
			(Directory.GetFiles(logDir, "nocatFarm-*").Length == 0) && (File.ReadAllText(Path.Combine(logDir, "gamerFarm-2026-11-01.log")) == "a day before\n")
			&& (File.ReadAllText(Path.Combine(logDir, "gamerFarm-2026-11-02.log")) == "before the update\nafter it\n"));

		// The add-on files.
		string plugDir = Path.Combine(onRoot, "plugins");
		Directory.CreateDirectory(plugDir);
		File.WriteAllText(Path.Combine(plugDir, "nocatfarm.rep4rep.dll"), "the add-on");
		File.WriteAllText(Path.Combine(plugDir, "nocatfarm.other.dll.new"), "waiting for a restart");
		File.WriteAllText(Path.Combine(plugDir, "gamerfarm.kept.dll"), "new");
		File.WriteAllText(Path.Combine(plugDir, "nocatfarm.kept.dll"), "old");
		File.WriteAllText(Path.Combine(plugDir, "mine.dll"), "somebody's own");
		GamerFarm.Core.OldNames.TakeOldAddons(plugDir);
		Check("old names: the add-on files take the new name, with what's waiting beside them; one already there is the one kept",
			(File.ReadAllText(Path.Combine(plugDir, "gamerfarm.rep4rep.dll")) == "the add-on") && File.Exists(Path.Combine(plugDir, "gamerfarm.other.dll.new"))
			&& (File.ReadAllText(Path.Combine(plugDir, "gamerfarm.kept.dll")) == "new") && (Directory.GetFiles(plugDir, "nocatfarm.*").Length == 0)
			&& File.Exists(Path.Combine(plugDir, "mine.dll")));
		Check("add-ons: a list's file name from before is read as the new one",
			(GamerFarm.Plugins.Addons.NewFileName("nocatfarm.rep4rep.dll") == "gamerfarm.rep4rep.dll") && (GamerFarm.Plugins.Addons.NewFileName("rep4rep.dll") == "rep4rep.dll"));

		// Backups made before 2.0.1 hold the settings under the old name.
		Check("backups: the settings under either name are the settings", (GamerFarm.Core.Backup.Kind("nocatFarm.json") == "settings")
			&& (GamerFarm.Core.Backup.Kind("gamerFarm.json") == "settings") && (GamerFarm.Core.Backup.Kind("logs/nocatFarm.json") == null));

		// The program's leftovers off Windows: the old .dll goes, the stand-in script stays while something starts it.
		string here = Path.Combine(onRoot, "app");
		Directory.CreateDirectory(here);
		foreach (string f in new[] { "gamerFarm.dll", "nocatFarm.dll", "nocatFarm.deps.json", "nocatFarm.runtimeconfig.json" }) {
			File.WriteAllText(Path.Combine(here, f), "x");
		}

		File.WriteAllText(Path.Combine(here, "nocatFarm"), "#!/bin/sh\nexec \"$(dirname \"$0\")/gamerFarm\" \"$@\"\n");
		Environment.SetEnvironmentVariable("GAMERFARM_STARTED_AS", "nocatFarm");
		Environment.SetEnvironmentVariable("NF_OK", null);
		GamerFarm.Core.OldNames.DropOldProgram(here);
		Check("old program off Windows: its .dll and .json files go; started through the old name by something (a unit), its script stays",
			!File.Exists(Path.Combine(here, "nocatFarm.dll")) && !File.Exists(Path.Combine(here, "nocatFarm.deps.json")) && File.Exists(Path.Combine(here, "nocatFarm"))
			&& File.Exists(Path.Combine(here, "gamerFarm.dll")));
		Environment.SetEnvironmentVariable("GAMERFARM_STARTED_AS", null);
		GamerFarm.Core.OldNames.DropOldProgram(here);
		Check("old program off Windows: ...nothing starts it any more - its script goes too", !File.Exists(Path.Combine(here, "nocatFarm")));
		File.WriteAllBytes(Path.Combine(here, "nocatFarm"), [0x7F, (byte) 'E', (byte) 'L', (byte) 'F', 1, 2, 3]);
		GamerFarm.Core.OldNames.DropOldProgram(here);
		Check("old program off Windows: a real program under the old name (not the script) is never taken", File.Exists(Path.Combine(here, "nocatFarm")));
	} finally {
		Environment.SetEnvironmentVariable("GAMERFARM_STARTED_AS", null);
		GamerFarm.Config.ConfigStore.UseRoot(realRoot);
		GamerFarm.Config.Live.Global = realGlobal;
		GamerFarm.Log.Suppressed = wasSuppressed;
		TestTemp.Gone(onRoot);
		TestTemp.Gone(onRoot2);
	}
}

// ── 2.0.1: the updater - the zips it takes, the service helper's folder, a zip from before 2.0.1 ───────────────────────
internal static void Block295() {
	MethodInfo isZipFor = typeof(GamerFarm.Core.SelfUpdate).GetMethod("IsZipFor", BindingFlags.NonPublic | BindingFlags.Static)!;
	bool ZipFor(string asset, string rid) => (bool) isZipFor.Invoke(null, [asset, rid])!;
	Check("update: this version never takes the zips made for updaters from before 2.0.1",
		!ZipFor("gamer.farm-old-updater-v2.0.1-portable.zip", "win-x64") && !ZipFor("gamer.farm-old-updater-v2.0.1_linux-x64.zip", "linux-x64")
		&& ZipFor("gamer.farm-v2.0.1-portable.zip", "win-x64") && ZipFor("gamer.farm-v2.0.1_linux-x64.zip", "linux-x64")
		&& ZipFor("nocat.farm-v1.9.3-portable.zip", "win-x64") && ZipFor("nocat.farm-v1.9.3_linux-x64.zip", "linux-x64"));
	// GitHub lists a release's files by name, and an updater from before 2.0.1 takes the first zip for its machine.
	string[] assets = [.. new[] { "gamer.farm-v2.0.1-portable.zip", "gamer.farm-v2.0.1-setup.exe", "gamer.farm-v2.0.1_linux-x64.zip", "gamer.farm-v2.0.1_linux-arm64.zip",
		"gamer.farm-old-updater-v2.0.1-portable.zip", "gamer.farm-old-updater-v2.0.1_linux-x64.zip", "gamer.farm-old-updater-v2.0.1_linux-arm64.zip",
		"gamerfarm.rep4rep.dll" }.Order(StringComparer.Ordinal)];
	string OldPick(string rid) => assets.First(a => a.EndsWith(".zip", StringComparison.Ordinal)
		&& (rid.StartsWith("win-", StringComparison.Ordinal) ? !a.Contains("linux", StringComparison.Ordinal) && !a.Contains("osx", StringComparison.Ordinal) : a.EndsWith("_" + rid + ".zip", StringComparison.Ordinal)));
	Check("update: an updater from before 2.0.1 picks the zip made for it, on every machine - and one up to 1.3.8 (the first zip) too",
		(OldPick("win-x64") == "gamer.farm-old-updater-v2.0.1-portable.zip") && (OldPick("linux-x64") == "gamer.farm-old-updater-v2.0.1_linux-x64.zip")
		&& (OldPick("linux-arm64") == "gamer.farm-old-updater-v2.0.1_linux-arm64.zip") && (assets.First(static a => a.EndsWith(".zip", StringComparison.Ordinal)) == "gamer.farm-old-updater-v2.0.1-portable.zip"),
		string.Join(", ", assets));

	string boxRoot = Path.Combine(TestTemp.Folder, "box-" + Guid.NewGuid().ToString("N")[..6]);

	try {
		Directory.CreateDirectory(Path.Combine(boxRoot, ".nocatfarm-update"));
		File.WriteAllText(Path.Combine(boxRoot, ".nocatfarm-update", "unit-ok"), "start-1\n");
		Check("service: under a unit from before 2.0.1, the helper's folder is its own, under the old name",
			GamerFarm.Core.SelfUpdate.BoxFor(boxRoot, "start-1") == ".nocatfarm-update" && (GamerFarm.Core.SelfUpdate.HelperFor(".nocatfarm-update") == "nocatfarm-service.sh"));
		Check("service: ...a stamp from another start isn't it", GamerFarm.Core.SelfUpdate.BoxFor(boxRoot, "start-2") == ".gamerfarm-update");
		Directory.CreateDirectory(Path.Combine(boxRoot, ".gamerfarm-update"));
		File.WriteAllText(Path.Combine(boxRoot, ".gamerfarm-update", "unit-ok"), "start-2\n");
		Check("service: under the unit 2.0.1 ships, the new folder and helper", GamerFarm.Core.SelfUpdate.BoxFor(boxRoot, "start-2") == ".gamerfarm-update"
			&& (GamerFarm.Core.SelfUpdate.HelperFor(".gamerfarm-update") == "gamerfarm-service.sh"));

		// 'update file' with a zip from before 2.0.1 (going back): its program under the old name is found and read.
		string selfDll = typeof(GamerFarm.Core.SelfUpdate).Assembly.Location;
		string oldZip = Path.Combine(boxRoot, "nocat.farm-v1.9.3-portable.zip");

		using (System.IO.Compression.ZipArchive z = System.IO.Compression.ZipFile.Open(oldZip, System.IO.Compression.ZipArchiveMode.Create)) {
			z.CreateEntry("nocatFarm.exe").Open().Dispose();
			// The program, its own name inside it the one from before - as a release before 2.0.1 has it.
			using Stream dll = z.CreateEntry("nocatFarm.dll").Open();
			byte[] then = File.ReadAllBytes(selfDll);
			System.Reflection.Metadata.MetadataReader md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(new System.Reflection.PortableExecutable.PEReader(new MemoryStream(then)));
			int at = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(then)).PEHeaders.MetadataStartOffset
				+ System.Reflection.Metadata.Ecma335.MetadataReaderExtensions.GetHeapMetadataOffset(md, System.Reflection.Metadata.Ecma335.HeapIndex.String)
				+ System.Reflection.Metadata.Ecma335.MetadataTokens.GetHeapOffset(md.GetAssemblyDefinition().Name);
			"nocatFarm"u8.ToArray().CopyTo(then, at);
			dll.Write(then);
		}

		(string? found, GamerFarm.Core.Said problem) = GamerFarm.Core.SelfUpdate.LookInZipFor(oldZip, "win-x64");
		Check("update file: a zip from before 2.0.1, its program under the old name, is read - going back to it works",
			found == $"{typeof(GamerFarm.Core.SelfUpdate).Assembly.GetName().Version!.Major}.{typeof(GamerFarm.Core.SelfUpdate).Assembly.GetName().Version!.Minor}.{typeof(GamerFarm.Core.SelfUpdate).Assembly.GetName().Version!.Build}",
			$"{found} {problem}");
	} finally {
		TestTemp.Gone(boxRoot);
	}

	string su = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", "Core", "SelfUpdate.cs")).Replace("\r\n", "\n");
	Check("swap scripts: the program started is the one the version going in has, and this one's is started again if it's put back",
		su.Contains("start \"\" /D \"%NF_HERE%\" \"%NF_HERE%\\%NF_PROG%\" %NF_ARGS%", StringComparison.Ordinal)
		&& su.Contains("start \"\" /D \"%NF_HERE%\" \"%NF_HERE%\\%NF_SELF%\" %NF_ARGS%", StringComparison.Ordinal)
		&& su.Contains("nohup \"$NF_HERE/$prog\" \"$@\"", StringComparison.Ordinal) && su.Contains("prog=$NF_SELF", StringComparison.Ordinal)
		&& su.Contains("swap.Environment[\"NF_PROG\"] = program;", StringComparison.Ordinal) && su.Contains("swap.Environment[\"NF_SELF\"] = ExeName;", StringComparison.Ordinal));
}

// ── 2.0.1: a plugin built for a version before 2.0.1 still loads ─────────────────────────────────────────────────────
internal static void Block296() {
	string addon = Path.Combine(AppContext.BaseDirectory, "gamerfarm.rep4rep.dll");
	byte[] now = File.ReadAllBytes(addon);

	// The same add-on as it was built before 2.0.1: its reference to the program, and to the types it uses from it, under the
	// old names - made here by turning each new name back, the way the loader turns them forward.
	byte[] Then(byte[] image) {
		using System.Reflection.PortableExecutable.PEReader pe = new(System.Collections.Immutable.ImmutableArray.Create(image));
		System.Reflection.Metadata.MetadataReader md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
		byte[] copy = (byte[]) image.Clone();
		int heap = pe.PEHeaders.MetadataStartOffset + System.Reflection.Metadata.Ecma335.MetadataReaderExtensions.GetHeapMetadataOffset(md, System.Reflection.Metadata.Ecma335.HeapIndex.String);
		System.Reflection.Metadata.AssemblyReferenceHandle app = md.AssemblyReferences.First(h => md.GetString(md.GetAssemblyReference(h).Name) == "gamerFarm");

		void Back(System.Reflection.Metadata.StringHandle s) {
			string v = md.GetString(s);
			int at = heap + System.Reflection.Metadata.Ecma335.MetadataTokens.GetHeapOffset(s);

			for (int i = v.IndexOf("amer", StringComparison.Ordinal); i > 0; i = v.IndexOf("amer", i + 1, StringComparison.Ordinal)) {
				if (v[i - 1] is 'G' or 'g') {
					(v[i - 1] == 'G' ? "Nocat"u8 : "nocat"u8).ToArray().CopyTo(copy, at + i - 1);
				}
			}
		}

		Back(md.GetAssemblyReference(app).Name);

		foreach (System.Reflection.Metadata.TypeReferenceHandle h in md.TypeReferences) {
			System.Reflection.Metadata.TypeReference t = md.GetTypeReference(h);
			System.Reflection.Metadata.EntityHandle scope = t.ResolutionScope;

			while (scope.Kind == System.Reflection.Metadata.HandleKind.TypeReference) {
				scope = md.GetTypeReference((System.Reflection.Metadata.TypeReferenceHandle) scope).ResolutionScope;
			}

			if ((scope.Kind == System.Reflection.Metadata.HandleKind.AssemblyReference) && ((System.Reflection.Metadata.AssemblyReferenceHandle) scope == app)) {
				Back(t.Namespace);
				Back(t.Name);
			}
		}

		return copy;
	}

	List<string> Refs(byte[] image) {
		using System.Reflection.PortableExecutable.PEReader pe = new(System.Collections.Immutable.ImmutableArray.Create(image));
		System.Reflection.Metadata.MetadataReader md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);

		return [.. md.AssemblyReferences.Select(h => md.GetString(md.GetAssemblyReference(h).Name)),
			.. md.TypeReferences.Select(h => md.GetTypeReference(h)).Select(t => md.GetString(t.Namespace) + "." + md.GetString(t.Name))];
	}

	byte[] then = Then(now);
	List<string> thenRefs = Refs(then);
	Check("old plugin: built before 2.0.1, it names nocatFarm and implements INocatPlugin",
		thenRefs.Contains("nocatFarm") && !thenRefs.Contains("gamerFarm") && thenRefs.Contains("NocatFarm.Plugins.INocatPlugin")
		&& !thenRefs.Any(static r => r.StartsWith("GamerFarm.", StringComparison.Ordinal)));
	byte[]? back = GamerFarm.Plugins.PluginHost.Retarget(then);
	Check("old plugin: the loader makes it this version's - byte for byte the one built for it", (back != null) && back.SequenceEqual(now));
	Check("old plugin: one built for this version is left as it is", GamerFarm.Plugins.PluginHost.Retarget(now) == null);
	Check("old plugin: and something that isn't a program at all is left alone", GamerFarm.Plugins.PluginHost.Retarget([1, 2, 3, 4]) == null);

	// Loaded the way the app loads one, from a file built before 2.0.1: its plugin is found.
	string oldDir = Path.Combine(TestTemp.Folder, "old-plugin-" + Guid.NewGuid().ToString("N")[..6]);
	Directory.CreateDirectory(oldDir);
	string oldFile = Path.Combine(oldDir, "nocatfarm.rep4rep.dll");
	File.WriteAllBytes(oldFile, then);
	Type contextType = typeof(GamerFarm.Plugins.PluginHost).GetNestedType("PluginContext", BindingFlags.NonPublic)!;
	object context = Activator.CreateInstance(contextType, [oldFile])!;
	Assembly loaded = (Assembly) contextType.GetMethod("LoadOwn", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(context, [oldFile])!;
	Type[] plugins = [.. loaded.GetTypes().Where(static t => typeof(GamerFarm.Plugins.IGamerPlugin).IsAssignableFrom(t) && !t.IsAbstract)];
	Check("old plugin: a file built before 2.0.1 loads, and its plugin is this version's IGamerPlugin", plugins.Length == 1, string.Join(", ", plugins.Select(static t => t.FullName)));
	Check("old plugin: ...and makes itself", plugins.Length == 1 && Activator.CreateInstance(plugins[0]) is GamerFarm.Plugins.IGamerPlugin { Name: "rep4rep" });
	((System.Runtime.Loader.AssemblyLoadContext) context).Unload();
	TestTemp.Gone(oldDir);
}

// ── 2.0.1: the add-on list - the build for this version, and the one every copy before 2.0.1 keeps getting ──────────────
internal static void Block297() {
	using System.Security.Cryptography.ECDsa key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
	string pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
	string sha1 = new('a', 64), sha2 = new('b', 64);
	byte[] list = System.Text.Encoding.UTF8.GetBytes($$"""
		{ "serial": 9, "addons": [ { "id": "rep4rep", "name": "rep4rep", "plugin": "rep4rep", "description": { "en": "x" },
		  "version": "1.0.2", "minAppVersion": "1.9.0", "file": "nocatfarm.rep4rep.dll",
		  "url": "https://github.com/VisaHolder/nocatfarm/releases/download/v2.0.0/nocatfarm.rep4rep.dll", "sha256": "{{sha1}}",
		  "current": { "version": "1.0.3", "minAppVersion": "2.0.1", "file": "gamerfarm.rep4rep.dll",
		    "url": "https://github.com/VisaHolder/gamerfarm/releases/download/v2.0.1/gamerfarm.rep4rep.dll", "sha256": "{{sha2}}" } } ] }
		""");
	string sig = Convert.ToBase64String(key.SignData(list, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
	IReadOnlyList<GamerFarm.Plugins.AddonEntry>? got = GamerFarm.Plugins.Addons.Parse(list, sig, pub, out GamerFarm.Core.Said why);
	Check("add-on list: this version takes the build made for it ('current')", got is [{ Version: "1.0.3", File: "gamerfarm.rep4rep.dll", MinAppVersion: "2.0.1" } e]
		&& (e.Sha256 == sha2) && e.Url.EndsWith("/v2.0.1/gamerfarm.rep4rep.dll", StringComparison.Ordinal), why.ToString());
	// What a copy from before 2.0.1 reads of the same list: only the fields outside "current" - the build made for it.
	using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(list);
	System.Text.Json.JsonElement top = doc.RootElement.GetProperty("addons")[0];
	Check("add-on list: a copy from before 2.0.1 still gets the build made for it, from where it takes one",
		(top.GetProperty("file").GetString() == "nocatfarm.rep4rep.dll") && (top.GetProperty("minAppVersion").GetString() == "1.9.0")
		&& top.GetProperty("url").GetString()!.StartsWith("https://github.com/VisaHolder/nocatfarm/releases/download/", StringComparison.Ordinal));
}
}
