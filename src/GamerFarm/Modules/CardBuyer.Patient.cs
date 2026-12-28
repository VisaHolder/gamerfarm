using GamerFarm.Config;
using GamerFarm.Core;

namespace GamerFarm.Modules;

/// <summary>2.3.0: patient buy orders, as the spending list keeps them.</summary>
public sealed partial class BuyLedger {
	/// <summary>
	/// 2.3.0: a patient buy order open on the market - one card, bid a little under the cheapest listing and left there. Its
	/// money counts as spent (<see cref="SpentSince"/>) until it fills (then it's a purchase like any) or is taken back.
	/// </summary>
	/// <param name="Key">Its own name in the list, so it's changed in place.</param>
	/// <param name="Price">What it bids for one card (the buyer's price, fees in); <paramref name="Tax"/>, the tax on Steam's fee on top.</param>
	/// <param name="Placed">When the first order for it went in, on Steam's clock - it's taken back that many days on, however often it moved up.</param>
	/// <param name="Order">Steam's id for the order now open; null until Steam gave one (then Steam's list of open buy orders finds it).</param>
	/// <param name="Filled">How many of <paramref name="Quantity"/> it has bought so far, for <paramref name="Paid"/>.</param>
	/// <param name="Raised">When it last moved up (or was looked at for that); null: never.</param>
	/// <param name="Steps">How many times it moved up.</param>
	/// <param name="Instant">The cheapest listing when it was placed - it never moves up past that.</param>
	/// <param name="Before">The copies of the card held when it was placed - a new one proves it bought, when Steam won't say.</param>
	/// <param name="Sent">When the order now open was sent (the first, or the one it moved up to).</param>
	public sealed record Bid(string Key, uint App, string Card, long Price, long Tax, int Currency, DateTime Placed, string? Order = null, int Quantity = 1, int Filled = 0,
		long Paid = 0, DateTime? Raised = null, int Steps = 0, long Instant = 0, string[]? Before = null, DateTime? Sent = null) {
		/// <summary>Cards it still has to buy.</summary>
		public int Left => Math.Max(0, Quantity - Filled);

		/// <summary>What it could still spend: its price and tax for each card still to buy.</summary>
		public long Holds => (Price + Tax) * Left;
	}

	private List<Bid> _bids = [];

	/// <summary>What the open patient buy orders could still spend. Under <see cref="_gate"/>.</summary>
	private long HeldLocked() => _bids.Sum(static b => b.Holds);

	/// <summary>2.3.0: what the open patient buy orders could still spend - part of <see cref="SpentSince"/>.</summary>
	public long HeldInBids {
		get {
			lock (_gate) {
				Load();

				return HeldLocked();
			}
		}
	}

	/// <summary>2.3.0: the patient buy orders open, the oldest first.</summary>
	public IReadOnlyList<Bid> Bids {
		get {
			lock (_gate) {
				Load();

				return [.. _bids.OrderBy(static b => b.Placed)];
			}
		}
	}

	/// <summary>2.3.0: the cards with a patient buy order open - never planned again meanwhile.</summary>
	public HashSet<string> BidCards {
		get {
			lock (_gate) {
				Load();

				return new(_bids.Select(static b => b.Card), StringComparer.Ordinal);
			}
		}
	}

	/// <summary>2.3.0: a patient buy order written down - BEFORE it's sent. False when it couldn't be saved.</summary>
	public bool AddBid(Bid bid) {
		lock (_gate) {
			Load();
			_bids.RemoveAll(b => b.Key == bid.Key);
			_bids.Add(bid);

			return Save();
		}
	}

	/// <summary>2.3.0: change a patient buy order (found by its key), or take it off the list (null). False when it couldn't be saved.</summary>
	public bool ReplaceBid(Bid old, Bid? now) => SettleBid(old, now, null);

	/// <summary>
	/// 2.3.0: a patient buy order changed or taken off (<paramref name="now"/> null) and, in the same write, what it came to
	/// added to the list - a purchase it made, or one Steam didn't say the end of. Never counted twice, never lost between
	/// two writes. False when it couldn't be saved.
	/// </summary>
	public bool SettleBid(Bid old, Bid? now, Entry? entry) {
		lock (_gate) {
			List<Entry> all = Load();
			int at = _bids.FindIndex(b => b.Key == old.Key);

			if (at >= 0) {
				if (now == null) {
					_bids.RemoveAt(at);
				} else {
					_bids[at] = now;
				}
			} else if (now != null) {
				_bids.Add(now);
			}

			if (entry != null) {
				all.Add(entry);
			}

			return Save();
		}
	}
}

/// <summary>
/// 2.3.0: "How to buy" patient - each card a buy order a little under the cheapest listing, left open for days instead of
/// filled at once; and the price history guard - no card bought at a spike well over its month's price.
/// </summary>
/// <remarks>
/// Money first, as everywhere in buying cards:
/// <list type="bullet">
/// <item>A bid is the higher of a cent over the highest buy order and "Patient orders: bid under the cheapest by" under the
/// cheapest listing - never over what buying it at once costs, never over the day's or the week's limits, the wallet (past
/// what's always kept) or about 10 times the wallet across every open buy order (Steam's own limit).</item>
/// <item>Written down before it's sent; its money counts as spent while it's open. Steam's list of open buy orders is read
/// at every round, so an order whose id never came back is found (not sent twice) and one that's gone is asked about.</item>
/// <item>Anything Steam doesn't say plainly - an order that finished long ago (eResult 8), one gone from the list with no
/// answer - becomes a purchase Steam didn't say the end of: counted as spent, proven by the inventory, or a week on counted
/// as bought. Never less spent.</item>
/// <item>Taken back after "Patient orders: days before taking back", when buying is turned off, when "How to buy" goes back
/// to instant, and when the wallet's currency changes.</item>
/// </list>
/// </remarks>
public sealed partial class CardBuyer {
	/// <summary>2.3.0: what one look did with patient buy orders.</summary>
	public sealed partial class Result {
		/// <summary>Patient buy orders placed this look, at what each bids (tax in).</summary>
		public List<(BuyStep Step, BuyCard Card, long Bid)> Placed { get; } = [];

		/// <summary>Patient buy orders found filled this look.</summary>
		public int Filled { get; set; }
	}

	/// <summary>2.3.0: whether "How to buy" is patient.</summary>
	public static bool Patient(BotConfig cfg) => cfg.BuyOrderMode == 1;

	/// <summary>Patient orders asked about a round, at most.</summary>
	public const int BidsALook = 20;

	/// <summary>An order sent with no id back, not on Steam's list after this long: it never went in or filled at once - counted until the inventory says.</summary>
	public static readonly TimeSpan BidUnanswered = TimeSpan.FromMinutes(15);

	/// <summary>Steam's open-order limit is about 10 times the wallet: kept under 9.5 times, every open order counted.</summary>
	public const int SteamOrderTimes = 95;

	/// <summary>When patient buy orders are next asked about between looks.</summary>
	private DateTime _nextBids = DateTime.MinValue;

	/// <summary>Whether patient buy orders are open and it's time to ask about them.</summary>
	public bool BidsDue(DateTime now) => (now >= _nextBids) && (Ledger.Bids.Count > 0);

	/// <summary>
	/// The bid for one card: the higher of a cent over the highest buy order and <paramref name="underPct"/> percent under the
	/// cheapest listing - never over that listing (what buying it at once costs), never under the market's 3 cents.
	/// </summary>
	public static long BidPrice(long lowest, long highestBid, int underPct) {
		if (lowest <= 0) {
			return 0;
		}

		long under = lowest * (100 - Math.Clamp(underPct, 1, 50)) / 100;
		long over = highestBid > 0 ? highestBid + 1 : 0;

		return Math.Min(lowest, Math.Max(3, Math.Max(under, over)));
	}

	/// <summary>One day's step up: a cent, or 2% on dearer cards.</summary>
	public static long RaiseStep(long price) => Math.Max(1, price * 2 / 100);

	/// <summary>
	/// A day on: a step over the old bid, or what a new order would bid today if that's more - never over <paramref name="cap"/>
	/// (the cheapest listing now, and what the card cost when it was placed). <paramref name="others"/>: the highest buy order
	/// that isn't ours (0: none).
	/// </summary>
	public static long RaisedPrice(long old, long lowest, long others, int underPct, long cap) =>
		Math.Min(cap, Math.Max(old + RaiseStep(old), BidPrice(lowest, others, underPct)));

	/// <summary>
	/// Room left under Steam's own limit for open buy orders (<see cref="SteamOrderTimes"/> tenths of the wallet): every order
	/// on Steam's list (the owner's too) and every one of ours not on it yet.
	/// </summary>
	public static long SteamOrderRoom(long balance, IReadOnlyList<OpenBuyOrder> steam, IEnumerable<BuyLedger.Bid> ours) {
		HashSet<string> listed = new(steam.Select(static o => o.Id), StringComparer.Ordinal);
		long used = steam.Sum(static o => o.Holds) + ours.Where(b => (b.Order == null) || !listed.Contains(b.Order)).Sum(static b => b.Holds);

		return (Math.Max(0, balance) * SteamOrderTimes / 10) - used;
	}

	/// <summary>Why <paramref name="cost"/> more can't go into buy orders now - null when it can: the limits, the wallet, Steam's limit.</summary>
	private string? NoRoom(long cost, CardMarket.Wallet wallet, IReadOnlyList<OpenBuyOrder> steam, long spentHere, DateTime at) {
		long dayLeft = BuyPlan.Limit(Bot.Cfg.BuyDailyLimit) - Ledger.SpentSince(at.AddDays(-1));
		long weekLeft = BuyPlan.Limit(Bot.Cfg.BuyWeeklyLimit) - Ledger.SpentSince(at.AddDays(-7));

		if (Ledger.Goal is { } goal) {
			dayLeft = weekLeft = GoalLeft(goal);
		}

		if ((cost > dayLeft) || (cost > weekLeft)) {
			return "that would go over the day's or the week's limit, open buy orders counted - nothing more placed";
		}

		if (cost > wallet.Balance - spentHere - BuyPlan.KeepCents(Bot.Cfg) - Ledger.HeldInBids) {
			return "the open buy orders would come to more than the wallet holds (past what's always kept) - nothing more placed";
		}

		return cost > SteamOrderRoom(wallet.Balance - spentHere, steam, Ledger.Bids)
			? "that would go over Steam's limit for open buy orders (about 10 times the wallet) - nothing more placed"
			: null;
	}

	/// <summary>
	/// 2.3.0: a card of the set at a spike - its price now more than "Don't buy at a price spike over" over its 30-day
	/// volume-weighted median. The problem in words, or null (no spike, the rule off, or no history to tell by).
	/// </summary>
	private async Task<string?> SpikeAsync(BuyStep step, int currency, CancellationToken ct) {
		int pct = Bot.Cfg.BuySpikePct;

		if (pct <= 0) {
			return null;
		}

		// Optional reads: with the hour's market requests nearly used up, they give way and the set buys as before.
		if (Limiters.MarketLeft(Bot.Name, DateTime.UtcNow) < step.Cards.Count + SetSale.HistorySpare) {
			return null;
		}

		foreach (BuyCard card in step.Cards) {
			PriceHistory? history;

			try {
				history = await _market.HistoryAsync(card.Hash, currency, ct).ConfigureAwait(false);
			} catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) {
				Log.Debug($"price history of {card.Name} not read: {Log.Describe(e)}", Bot.Name);

				continue;
			}

			long now = _prices.Recent(card.Hash, currency, DateTime.UtcNow)?.Lowest is long seen and > 0 ? seen : card.Price;

			if (PriceHistories.Spike(history, now, pct)) {
				return $"{step.Game}: {card.Name} costs {BuyPlan.Money(now, currency)} now, more than {pct}% over its 30-day price of {BuyPlan.Money(history!.Month ?? 0, currency)} - the set waits for the price to come down";
			}
		}

		return null;
	}

	/// <summary>
	/// 2.3.0: one set's cards as patient buy orders - each a little under the cheapest listing, left open. The whole set's
	/// room is checked first (the limits, the wallet, Steam's limit, the most open at once), so a set is never left half
	/// bid for lack of money. False to stop the look there (said why in the result).
	/// </summary>
	private async Task<bool> BidStepAsync(BuyStep step, int currency, Result result, CancellationToken ct) {
		IReadOnlyList<OpenBuyOrder>? steam;

		try {
			steam = await _market.PatientOrdersAsync(ct).ConfigureAwait(false);
		} catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) {
			Log.Debug(new Said("couldn't read the open buy orders: {0}", Log.Describe(e)), Bot.Name);
			steam = null;
		}

		if (steam == null) {
			result.Problem = "Steam's list of open buy orders couldn't be read - no patient buy orders placed, it looks again next time";

			return false;
		}

		// One buy order a card on Steam: one already open for a card of the set (the owner's, or one of ours) - the set waits.
		if (step.Cards.FirstOrDefault(c => steam.Any(o => o.Hash == c.Hash)) is { } taken) {
			result.Problem = $"{step.Game}: a buy order for {taken.Name} is already open on the market - the set waits";

			return true;
		}

		int max = Math.Clamp(Bot.Cfg.BuyPatientMaxOrders, 1, 100);

		if (Ledger.Bids.Count + step.Cards.Count > max) {
			result.Problem = $"{step.Game}: {step.Cards.Count} more patient buy order(s) would be over the most open at once ({max}) - it waits for open ones to fill or be taken back";
			result.Lasting = true;

			return false;
		}

		CardMarket.Wallet? wallet = await _market.WalletAsync(ct).ConfigureAwait(false);

		if (wallet is not { } w || (w.Currency != currency) || (BuyPlan.BlockOf(w) != BuyBlock.None)) {
			result.Problem = "Steam didn't say what's in its wallet, or how its purchases are confirmed - nothing more bought";

			return false;
		}

		int pct = Math.Clamp(Bot.Cfg.BuyPatientUnderPct, 1, 50);
		DateTime at = await _clock(ct).ConfigureAwait(false);

		// The whole set at the cheapest listings first, tax in: a bid is never over the cheapest listing, so the real bids
		// can't come to more than this - whatever buy orders are already on the cards.
		if (NoRoom(step.Cards.Sum(c => c.Price + w.FeeTax(c.Price)), w, steam, 0, at) is { } whole) {
			result.Problem = whole;

			return false;
		}

		IReadOnlyDictionary<string, IReadOnlyList<string>>? held = await HeldAsync(fresh: false, ct).ConfigureAwait(false);
		int placed = 0, got = 0;
		long spentHere = 0, bidHere = 0;
		List<string> placedKeys = [];
		bool saved = true;

		foreach (BuyCard card in step.Cards) {
			if (placed + got > 0) {
				await Task.Delay(Bot.Cfg.LegitMode ? Rng.Seconds(20, 90) : Rng.Seconds(3, 10), ct).ConfigureAwait(false);
			}

			if (Stopped(midSet: placed + got > 0) is { } stop) {
				result.Problem = stop.Problem == "buying cards is off" ? "buying cards was turned off - stopped" : stop.Problem;
				result.Lasting = stop.Lasting;

				break;
			}

			CardMarket.Book? last = await _market.BookAsync(card.Hash, ct).ConfigureAwait(false);

			if (last != null) {
				_prices.Remember(card.Hash, last, DateTime.UtcNow);
			}

			if (last is not { } book || (book.Lowest <= 0) || (book.Currency != currency)) {
				result.Problem = $"{card.Name} isn't on the market at a price it can read now - it looks again next time";

				break;
			}

			if (book.Lowest > card.Price) {
				result.Problem = $"{card.Name} costs more than planned now ({BuyPlan.Money(book.Lowest, currency)}, was {BuyPlan.Money(card.Price, currency)}) - it looks again next time";

				break;
			}

			long bid = BidPrice(book.Lowest, book.HighestBid, pct);
			long tax = w.FeeTax(bid);
			at = await _clock(ct).ConfigureAwait(false);

			if (NoRoom(bid + tax, w, steam, spentHere, at) is { } full) {
				result.Problem = full;

				break;
			}

			BuyLedger.Bid fresh = new(Guid.NewGuid().ToString("N"), step.App, card.Hash, bid, tax, currency, at, Instant: book.Lowest,
				Before: held == null ? null : [.. held.GetValueOrDefault(card.Hash) ?? []], Sent: at);
			(BuyAnswer answer, saved) = await SendBidAsync(fresh, w, at, ct).ConfigureAwait(false);

			if (!saved) {
				result.Problem = "the list of what it spent on cards couldn't be saved, so it stopped buying until gamer.farm starts again";
				result.Lasting = true;

				break;
			}

			switch (answer.Result) {
				case BuyResult.Open:
					placed++;
					placedKeys.Add(fresh.Key);
					bidHere += bid + tax;
					result.Placed.Add((step, card, bid + tax));

					continue;
				case BuyResult.Bought:
					long paid = Paid(answer, bid + tax);
					got++;
					spentHere += paid;
					result.Bought.Add((step, card, paid));
					Log.Good(new Said("bought {0} ({1}) · {2}", card.Name, step.Game, BuyPlan.Money(paid, currency)), Bot.Name);

					continue;
				case BuyResult.Unsure:
					Log.Warn(new Said("unsure if {0} was bought · counted as spent", card.Name), Bot.Name);
					result.Problem = $"{UnsureText} the buy order for {card.Name} went in ({answer.Message}) - counted as spent, and looked for on Steam's list of open buy orders next time";

					break;
				case BuyResult.Waiting:
					result.Problem = "Steam wants each buy order confirmed in the Steam app, and patient orders can't wait for your phone - nothing placed. Add this account's authenticator here, or set \"How to buy\" to instant";
					result.Lasting = true;

					break;
				case BuyResult.Refused when answer.Leftover:
					result.Problem = $"Steam says a buy order for {card.Name} is already open on the market - nothing placed for it";

					break;
				case BuyResult.Refused when answer.Message == SteamCardMarket.OverOrderLimit:
					result.Problem = "Steam says the open buy orders are at its limit (about 10 times the wallet) - nothing more placed until some fill or are taken back";
					result.Lasting = true;

					break;
				case BuyResult.Refused:
					if (MarketHold.Classify(answer.Message) == MarketHold.Refusal.NotAllowed) {
						MarketHold.Refused(Bot, MarketHold.Refusal.NotAllowed, DateTime.UtcNow, selling: false);
					}

					result.Problem = $"Steam turned it down{(answer.Message.Length > 0 ? $": {answer.Message}" : "")}";
					result.Lasting = true;

					break;
				case BuyResult.Gone:
					result.Problem = $"the buy order for {card.Name} closed at once with nothing bought - it looks again next time";

					break;
				default:
					result.Problem = $"the buy order for {card.Name} couldn't be sent to Steam - nothing placed, it looks again soon";

					break;
			}

			break;
		}

		// All or nothing: a set that stopped part way has the orders it placed taken back at once - each asked about, so one
		// that filled meanwhile is a purchase (counted), never dropped.
		if ((placed + got < step.Cards.Count) && (placed > 0)) {
			int filled = await TakeBackStepAsync(placedKeys, ct).ConfigureAwait(false);
			result.Placed.RemoveAll(p => ReferenceEquals(p.Step, step));
			result.Filled += filled;
			result.Problem += $" - the {placed} buy order(s) already placed for {step.Game} were taken back{(filled > 0 ? $" ({filled} had filled, counted as bought)" : "")}";
			placed = 0;
		}

		if (!saved) {
			return false;
		}

		if (placed > 0) {
			Log.Info(new Said("{0}: {1} patient buy order(s) placed · {2} in all · taken back after {3} day(s) if nobody sells", step.Game, placed,
				BuyPlan.Money(bidHere, currency), Math.Clamp(Bot.Cfg.BuyPatientDays, 1, 30)), Bot.Name);
		}

		if (got == step.Cards.Count) {
			result.Finished.Add(step);
			BotManager.ModuleOf<BadgeCraft>(Bot)?.LookSoon(setComplete: true, bought: true);
		}

		return (placed + got == step.Cards.Count) && (result.Problem.Length == 0);
	}

	/// <summary>
	/// The patient orders a set placed before it stopped part way, taken back now (asked, cancelled, asked again): nothing
	/// bought - off the list; filled meanwhile - a purchase; not said - counted until Steam or the inventory says. One whose
	/// id never came back stays (counted, and found on Steam's list or counted at the next round). How many had filled.
	/// </summary>
	private async Task<int> TakeBackStepAsync(IReadOnlyList<string> keys, CancellationToken ct) {
		int filled = 0;
		bool unsure = false;
		bool asked = false;

		foreach (string key in keys) {
			if (Ledger.Bids.FirstOrDefault(b => b.Key == key) is not { Order: { } order } bid) {
				continue;
			}

			// A human-mode account takes them back one by one, a little apart - not all in the same second. Shutting down
			// cuts the wait short, never the taking back.
			if (asked && Bot.Cfg.LegitMode) {
				await PauseAsync(Rng.Seconds(10, 40), ct).ConfigureAwait(false);
			}

			asked = true;
			BuyAnswer answer;

			try {
				answer = await _market.CheckOrderAsync(order, bid.Holds, bid.Card, CancellationToken.None).ConfigureAwait(false);
			} catch (Exception e) {
				answer = new BuyAnswer(BuyResult.Unsure, bid.Holds, Log.Describe(e), order);
			}

			if (!TakenBack(bid, answer, await _clock(CancellationToken.None).ConfigureAwait(false), new BuyCard(bid.Card, 0).Name, ref filled, ref unsure)) {
				CantSave();
			}
		}

		return filled;
	}

	/// <summary>
	/// One patient buy order sent: written down first, its id noted the moment Steam gives it, then set straight by the answer
	/// - open (kept), bought at once (a purchase), Steam said no or nothing went in (off the list), unsure (kept with no id:
	/// Steam's list of open buy orders finds it, or it's counted as a purchase Steam didn't say the end of). Saved is false
	/// when the list couldn't be written.
	/// </summary>
	private async Task<(BuyAnswer Answer, bool Saved)> SendBidAsync(BuyLedger.Bid bid, CardMarket.Wallet wallet, DateTime at, CancellationToken ct) {
		if (!Ledger.AddBid(bid)) {
			Ledger.ReplaceBid(bid, null);
			CantSave();

			return (new BuyAnswer(BuyResult.NotSent, 0, "the list couldn't be saved"), false);
		}

		BuyLedger.Bid current = bid;
		BuyAnswer answer;

		try {
			answer = await _market.PlaceBidAsync(new BuyOrder(bid.App, bid.Card, bid.Price, bid.Tax, wallet), id => {
				BuyLedger.Bid noted = current with { Order = id };

				if (!Ledger.ReplaceBid(current, noted)) {
					_cantSave = true;
				}

				current = noted;
			}, ct).ConfigureAwait(false);
		} catch (Exception e) {
			// Whatever broke, it may have been sent: kept, and found on Steam's list or counted.
			answer = new BuyAnswer(BuyResult.Unsure, bid.Holds, Log.Describe(e));
		}

		BuyLedger.Bid withId = (answer.Order != null) && (current.Order == null) ? current with { Order = answer.Order } : current;
		bool saved = answer.Result switch {
			BuyResult.Bought => Ledger.SettleBid(current, null, Bought(withId, withId.Left, Paid(answer, withId.Holds), at)),
			BuyResult.Open or BuyResult.Unsure => ReferenceEquals(withId, current) || Ledger.ReplaceBid(current, withId),
			_ => Ledger.ReplaceBid(current, null)
		};

		if (!saved || _cantSave) {
			CantSave();

			return (answer, false);
		}

		return (answer, true);
	}

	/// <summary>A patient order's purchase, as the spending list counts it: from <paramref name="at"/>, at what it paid.</summary>
	private static BuyLedger.Entry Bought(BuyLedger.Bid bid, int copies, long paid, DateTime at) =>
		new(at, paid, bid.Currency, bid.App, bid.Card, Order: bid.Order, Key: Guid.NewGuid().ToString("N"), Tax: bid.Tax * Math.Max(1, copies));

	/// <summary>
	/// A patient order Steam doesn't say the end of: off the bids, onto the list as a purchase not known yet - counted as spent,
	/// asked about (and taken back if it's somehow open), proven by the inventory, or a week on counted as bought.
	/// </summary>
	private bool HandOff(BuyLedger.Bid bid, DateTime now) =>
		Ledger.SettleBid(bid, null, new BuyLedger.Entry(now, bid.Holds, bid.Currency, bid.App, bid.Card, Pending: true, Order: bid.Order, Key: Guid.NewGuid().ToString("N"),
			Tax: bid.Tax * Math.Max(1, bid.Left), Before: bid.Before));

	/// <summary>A wait between two steps of a round: false when it was cut short by shutting down (nothing is half done across it).</summary>
	private static async Task<bool> PauseAsync(TimeSpan wait, CancellationToken ct) {
		try {
			await Task.Delay(wait, ct).ConfigureAwait(false);

			return true;
		} catch (OperationCanceledException) {
			return false;
		}
	}

	/// <summary>Taken back or moved up a round at most on a human-mode account (2 or 3, random) - the rest wait for the next round.</summary>
	public const int HumanActsMin = 2, HumanActsMax = 3;

	/// <summary>2.3.0: a round of the patient buy orders between looks (<see cref="BidsDue"/>), one look at a time.</summary>
	public async Task<Result> BidRoundAsync(CancellationToken ct) {
		Result result = new();
		await BusyGate.WaitAsync(ct).ConfigureAwait(false);

		try {
			if (await BidsLockedAsync(ct, result).ConfigureAwait(false)) {
				await ProveAsync(justBought: false, ct).ConfigureAwait(false);
			}
		} finally {
			BusyGate.Release();
			_nextBids = DateTime.UtcNow + Rng.Minutes(50, 80);
		}

		return result;
	}

	/// <summary>
	/// 2.3.0: every patient buy order asked about, against Steam's list of open buy orders (read once): filled (all or part) -
	/// a purchase; closed with nothing bought (cancelled on Steam) - off the list; closed with what it bought not said, or gone
	/// from the list with no answer - counted as a purchase Steam didn't say the end of; an order whose id never came back -
	/// found on the list by its card and price, or counted. Then the open ones: taken back after their days (or when buying
	/// is off, "How to buy" is instant again, or the wallet's currency changed), otherwise moved up a step a day. True when
	/// one was left unsure.
	/// </summary>
	private async Task<bool> BidsLockedAsync(CancellationToken ct, Result? result) {
		IReadOnlyList<BuyLedger.Bid> bids = Ledger.Bids;

		if (bids.Count == 0) {
			return false;
		}

		// A human-mode account leaves its orders alone outside its own day: nothing read, taken back or moved up at 4am. Their
		// money stays counted meanwhile, and the first round of its day does whatever came due in the night.
		if (!HumanMode.UpFor(Bot)) {
			return false;
		}

		DateTime now = await _clock(ct).ConfigureAwait(false);
		IReadOnlyList<OpenBuyOrder>? steam = null;
		CardMarket.Wallet? wallet = null;

		try {
			// Only the market's own query decides here - never the page read behind it, which shows no orders at all on the
			// rebuilt market: every order would look gone, and the owner's own would be hidden.
			steam = await _market.PatientOrdersAsync(ct).ConfigureAwait(false);
			wallet = await _market.WalletAsync(ct).ConfigureAwait(false);
		} catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) {
			Log.Debug(new Said("couldn't read the open buy orders: {0}", Log.Describe(e)), Bot.Name);
		}

		BotConfig cfg = Bot.Cfg;
		bool off = !On(Bot) || !Patient(cfg);
		TimeSpan days = TimeSpan.FromDays(Math.Clamp(cfg.BuyPatientDays, 1, 30));
		HashSet<string> known = new(Ledger.All.Select(static e => e.Order).Concat(bids.Select(static b => b.Order)).OfType<string>(), StringComparer.Ordinal);
		bool unsure = false;
		int filled = 0;

		// A human-mode account: a few orders taken back or moved up a round, a while apart, and its status reads spaced out -
		// with Steam's list unread, only one or two orders (picked at random) are asked about directly. What's left over
		// waits for the next round, its money counted all along.
		bool human = cfg.LegitMode;
		int acts = 0, mostActs = human ? Rng.Next(HumanActsMin, HumanActsMax + 1) : int.MaxValue;
		int reads = 0, mostReads = human && (steam == null) ? Rng.Next(1, 3) : int.MaxValue;
		IEnumerable<BuyLedger.Bid> round = human && (steam == null) ? bids.OrderBy(static _ => Rng.Next(0, int.MaxValue)).Take(BidsALook) : bids.Take(BidsALook);

		bool Saved(bool ok) {
			if (!ok) {
				CantSave();
			}

			return ok;
		}

		foreach (BuyLedger.Bid first in round) {
			if (ct.IsCancellationRequested || _cantSave) {
				break;
			}

			BuyLedger.Bid bid = first;
			string name = new BuyCard(bid.Card, 0).Name;

			// ── no id back from Steam: found on its list by card and price, or - a while on and not there - counted
			if (bid.Order == null) {
				if (steam == null) {
					continue;
				}

				// Matched only while it's fresh, and only a one-card order at its price - never the owner's own order for the card.
				bool fresh = now - (bid.Sent ?? bid.Placed) < BidUnanswered;

				if (fresh && steam.FirstOrDefault(o => (o.Hash == bid.Card) && (o.Quantity == 1) && ((o.Price == bid.Price) || (o.Price == bid.Price + bid.Tax)) && !known.Contains(o.Id)) is { } found) {
					BuyLedger.Bid noted = bid with { Order = found.Id };

					if (!Saved(Ledger.ReplaceBid(bid, noted))) {
						break;
					}

					known.Add(found.Id);
					bid = noted;
				} else if (!fresh) {
					if (!Saved(HandOff(bid, now))) {
						break;
					}

					unsure = true;
					Log.Debug($"buy order for {name} · never on Steam's list of open buy orders · counted until the inventory says", Bot.Name);

					continue;
				} else {
					continue;
				}
			}

			OpenBuyOrder? listed = steam?.FirstOrDefault(o => o.Id == bid.Order);

			// ── what it did: asked whenever Steam's list doesn't plainly show it still open and untouched
			if ((steam == null) || (listed == null) || ((listed.Remaining >= 0) && (listed.Remaining < bid.Left))) {
				if (reads >= mostReads) {
					continue;
				}

				if (human && (reads > 0) && !await PauseAsync(steam == null ? Rng.Seconds(20, 90) : Rng.Seconds(5, 20), ct).ConfigureAwait(false)) {
					break;
				}

				reads++;
				SteamCardMarket.OrderStatus? status;

				try {
					status = await _market.BidStatusAsync(bid.Order!, bid.Card, ct).ConfigureAwait(false);
				} catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) {
					Log.Debug($"buy order {bid.Order} · status not read · {Log.Describe(e)}", Bot.Name);
					status = null;
				}

				if (status is { Bought: > 0 } s) {
					// Filled - all of it, or part of an order of more than one.
					int newly = Math.Max(0, Math.Min(bid.Quantity, s.Bought) - bid.Filled);
					bool done = (s.Active == 0) || (s.Remaining == 0) || (s.Bought >= bid.Quantity);
					long paid = Math.Max(newly * (bid.Price + bid.Tax), s.Paid - bid.Paid);
					BuyLedger.Bid? rest = done ? null : bid with { Filled = bid.Filled + newly, Paid = Math.Max(bid.Paid, s.Paid) };

					if (!Saved(Ledger.SettleBid(bid, rest, newly > 0 ? Bought(bid, newly, paid, now) : null))) {
						break;
					}

					if (newly > 0) {
						filled += newly;
						Log.Good(new Said("bought {0} ({1}) · {2}", name, GameNames.Of(bid.App), BuyPlan.Money(paid, bid.Currency)), Bot.Name);
					}

					if (done) {
						continue;
					}

					bid = rest!;
				}

				// Steam's list not read this round: only a fill Steam itself said is written down - nothing is taken for gone,
				// taken back, moved up or counted on a guess.
				if (steam == null) {
					continue;
				}

				if (status is { Bought: > 0 }) {
					// partly filled, still open: carries on below
				} else if (status is { Gone: true }) {
					// Closed with nothing bought: cancelled on Steam (by hand, or by Steam itself).
					if (!Saved(Ledger.ReplaceBid(bid, null))) {
						break;
					}

					Log.Info(new Said("buy order for {0} closed on Steam · nothing bought", name), Bot.Name);

					continue;
				} else if (status is { Active: 0 }) {
					// Closed, and what it bought isn't said (an old order, eResult 8): counted until the inventory or a week says.
					if (!Saved(HandOff(bid, now))) {
						break;
					}

					unsure = true;
					Log.Warn(new Said("unsure if {0} was bought · counted as spent", name), Bot.Name);

					continue;
				} else if (status is not { Active: > 0 }) {
					// No answer (signed out, an error): gone from a list read whole - it finished somewhere, so it's counted;
					// otherwise kept as it is for the next round.
					if ((steam != null) && (listed == null)) {
						if (!Saved(HandOff(bid, now))) {
							break;
						}

						unsure = true;
						Log.Warn(new Said("unsure if {0} was bought · counted as spent", name), Bot.Name);
					}

					continue;
				}
			}

			// ── still open
			bool changed = (wallet is { } wl && (wl.Currency != bid.Currency)) || (listed is { Currency: > 0 } lc && (lc.Currency != bid.Currency));

			bool due = off || changed || (now - bid.Placed >= days);
			bool raise = !due && cfg.BuyPatientRaise && (now - (bid.Raised ?? bid.Placed) >= TimeSpan.FromDays(1)) && (steam != null) && (wallet != null);

			// Taking back and moving up show on the account: a human-mode account does a few a round, while its day's gate is open
			// (not straight after waking or buying), a while apart. One left over stays due for the next round.
			if (human && (due || raise)) {
				if ((acts >= mostActs) || !Gate.OpenForARound) {
					continue;
				}

				if ((acts > 0) && !await PauseAsync(Rng.Seconds(20, 90), ct).ConfigureAwait(false)) {
					break;
				}

				acts++;
			}

			if (due) {
				BuyAnswer answer;

				try {
					answer = await _market.CheckOrderAsync(bid.Order!, bid.Holds, bid.Card, ct).ConfigureAwait(false);
				} catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) {
					Log.Debug($"buy order {bid.Order} · not taken back yet · {Log.Describe(e)}", Bot.Name);

					continue;
				}

				Log.Debug($"buy order for {name} · taking it back ({(off ? "buying is off or instant" : changed ? "the wallet's currency changed" : "its days are up")}) · {answer.Result}", Bot.Name);

				if (!Saved(TakenBack(bid, answer, now, name, ref filled, ref unsure))) {
					break;
				}

				Gate.Acted();

				continue;
			}

			if (raise) {
				(bool ok, int got, bool lost) = await RaiseAsync(bid, wallet!, steam!, now, ct).ConfigureAwait(false);
				filled += got;
				unsure |= lost;

				// The old order taken back (moved up, or found filled): other things that show on the account wait a little.
				if (Ledger.Bids.All(b => b.Key != bid.Key)) {
					Gate.Acted();
				}

				if (!ok) {
					break;
				}
			}
		}

		if (filled > 0) {
			if (result != null) {
				result.Filled += filled;
			}

			BotManager.ModuleOf<BadgeCraft>(Bot)?.LookSoon(setComplete: Ledger.Bids.Count == 0, bought: true);
		}

		return unsure;
	}

	/// <summary>A patient order taken back (asked, cancelled, asked again), and the list set straight. False when it couldn't be saved.</summary>
	private bool TakenBack(BuyLedger.Bid bid, BuyAnswer answer, DateTime now, string name, ref int filled, ref bool unsure) {
		switch (answer.Result) {
			case BuyResult.Bought:
				long paid = Paid(answer, bid.Holds);

				if (!Ledger.SettleBid(bid, null, Bought(bid, bid.Left, paid, now))) {
					return false;
				}

				filled += bid.Left;
				Log.Good(new Said("bought {0} ({1}) · {2}", name, GameNames.Of(bid.App), BuyPlan.Money(paid, bid.Currency)), Bot.Name);

				return true;
			case BuyResult.Gone:
				if (!Ledger.ReplaceBid(bid, null)) {
					return false;
				}

				Log.Info(new Said("buy order for {0} taken back · nothing bought", name), Bot.Name);

				return true;
			default:
				// Not said for sure: counted, and asked about (and taken back) by the usual sweep until Steam says.
				unsure = true;

				return HandOff(bid, now);
		}
	}

	/// <summary>
	/// A day on, one patient order moved up a step: the cheapest listing read now, the new bid worked out (never over that
	/// listing nor what the card cost when it was placed), its extra money checked against the limits, the wallet and Steam's
	/// limit - then the old order taken back (Steam keeps one a card) and the new one placed, keeping when the first went in.
	/// Filled meanwhile: bought, nothing new placed. Ok is false when the list couldn't be saved.
	/// </summary>
	private async Task<(bool Ok, int Filled, bool Unsure)> RaiseAsync(BuyLedger.Bid bid, CardMarket.Wallet wallet, IReadOnlyList<OpenBuyOrder> steam, DateTime now, CancellationToken ct) {
		string name = new BuyCard(bid.Card, 0).Name;
		BuyLedger.Bid looked = bid with { Raised = now };

		if ((wallet.Currency != bid.Currency) || (BuyPlan.BlockOf(wallet) != BuyBlock.None) || (Stopped() != null)) {
			return (true, 0, false);
		}

		CardMarket.Book? book = await _market.BookAsync(bid.Card, ct).ConfigureAwait(false);

		// Nobody selling now, or a price it can't read: it stays as it is (and is taken back after its days).
		if (book is not { } b || (b.Lowest <= 0) || (b.Currency != bid.Currency)) {
			return (true, 0, false);
		}

		long cap = bid.Instant > 0 ? Math.Min(b.Lowest, bid.Instant) : b.Lowest;
		long price = RaisedPrice(bid.Price, b.Lowest, b.HighestBid > bid.Price ? b.HighestBid : 0, Bot.Cfg.BuyPatientUnderPct, cap);
		long tax = wallet.FeeTax(price);

		if ((price <= bid.Price) || (NoRoom(price + tax - (bid.Price + bid.Tax), wallet, steam, 0, now) is not null)) {
			return (Ledger.ReplaceBid(bid, looked) || Fail(), 0, false);
		}

		BuyAnswer back;

		try {
			back = await _market.CheckOrderAsync(bid.Order!, bid.Holds, bid.Card, ct).ConfigureAwait(false);
		} catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) {
			Log.Debug($"buy order {bid.Order} · not moved up · {Log.Describe(e)}", Bot.Name);

			return (true, 0, false);
		}

		if (back.Result != BuyResult.Gone) {
			int filled = 0;
			bool unsure = false;

			return (TakenBack(bid, back, now, name, ref filled, ref unsure) || Fail(), filled, unsure);
		}

		if (!Ledger.ReplaceBid(bid, null)) {
			return (Fail(), 0, false);
		}

		BuyLedger.Bid next = bid with { Key = Guid.NewGuid().ToString("N"), Order = null, Price = price, Tax = tax, Raised = now, Steps = bid.Steps + 1, Sent = now, Filled = 0, Paid = 0 };
		(BuyAnswer answer, bool saved) = await SendBidAsync(next, wallet, now, ct).ConfigureAwait(false);

		if (!saved) {
			return (false, 0, false);
		}

		switch (answer.Result) {
			case BuyResult.Open:
				Log.Info(new Said("buy order for {0} moved up to {1}", name, BuyPlan.Money(price + tax, bid.Currency)), Bot.Name);

				return (true, 0, false);
			case BuyResult.Bought:
				Log.Good(new Said("bought {0} ({1}) · {2}", name, GameNames.Of(bid.App), BuyPlan.Money(Paid(answer, price + tax), bid.Currency)), Bot.Name);

				return (true, 1, false);
			case BuyResult.Unsure:
				return (true, 0, true);
			default:
				Log.Info(new Said("buy order for {0} taken back · nothing bought", name), Bot.Name);
				Log.Debug($"buy order for {name} · the higher one wasn't placed: {answer.Result} {answer.Message}", Bot.Name);

				return (true, 0, false);
		}

		bool Fail() {
			CantSave();

			return false;
		}
	}
}
