using GamerFarm.Core;

namespace GamerFarm.Modules;

/// <summary>
/// The slow background facts an account needs but nothing has to wait for: what's in its library, which games are
/// still inside their refund window, and what its inventory is worth.
///
/// A module of its own rather than a few lines in the heartbeat, because these take real time - pricing a large
/// inventory is hundreds of rate-limited market lookups - and the heartbeat is the one loop that must keep
/// ticking. Sharing it meant a status line could arrive three minutes late while a price sweep finished.
///
/// Everything here throttles itself, so the loop can be simple: ask often, and let each part decide it has
/// nothing to do yet.
/// </summary>
public sealed class Upkeep(Bot bot) : BotModule(bot) {
	public override string Name => "upkeep";

	/// <summary>Nothing to show - this module exists to keep other people's numbers true.</summary>
	public override string Status => "";

	/// <summary>How stale the library and the inventory may get. Six hours flat for a robot; a human-mode account picks
	/// 5-9 hours afresh after each read, so its page loads don't land on the same clock every day.</summary>
	private TimeSpan _libraryAge = TimeSpan.FromHours(6), _inventoryAge = TimeSpan.FromHours(6);
	private DateTime _librarySeen, _inventorySeen;

	private TimeSpan AgeFor(ref TimeSpan age, ref DateTime seen, DateTime readAt) {
		if (!Bot.Cfg.LegitMode) {
			return TimeSpan.FromHours(6);
		}

		if (readAt != seen) {
			seen = readAt;
			age = Rng.Minutes(300, 540);
		}

		return age;
	}

	protected override async Task RunAsync(CancellationToken ct) {
		// A human-mode account doesn't open its inventory the second it signs in: a short while first.
		if (Bot.Cfg.LegitMode && !await Sleep(Rng.Seconds(30, 180), ct).ConfigureAwait(false)) {
			return;
		}

		while (!ct.IsCancellationRequested) {
			if (Bot.IsOnline) {
				// Asked every 30 seconds, so a part that keeps failing the same way is said once an hour, not 120 times.
				string key = $"hiccup:{Name}:{Bot.Name}";

				try {
					// Not in a human-mode account's quiet hours (always for a robot).
					if (!HumanMode.QuietHours(Bot)) {
						await Bot.Library.RefreshIfStaleAsync(AgeFor(ref _libraryAge, ref _librarySeen, Bot.Library.RefreshedAt), ct).ConfigureAwait(false);
					}

					await Bot.Refunds.RefreshAsync(ct).ConfigureAwait(false);
					// The inventory is a community page loaded under the account: only once a human-mode account is up and
					// settled in - not asleep, not on a break offline, not in the first minutes after waking.
					if (HumanMode.UpFor(Bot)) {
						await Bot.Inventory.RefreshIfStaleAsync(AgeFor(ref _inventoryAge, ref _inventorySeen, Bot.Inventory.ReadAt), ct).ConfigureAwait(false);
					}
					// One queued key at a time, and only ONE account drives it - the queue is shared, so every
					// account running this would be several accounts racing each other for the same key. The first
					// account that's actually signed in: the first in the list being offline stalled the whole queue.
					if ((BotManager.Instance?.All.FirstOrDefault(static b => b.IsOnline && b.Web.Ready)?.Name == Bot.Name) && (KeyQueue.Count > 0)) {
						await Redeeming.WorkQueueAsync(BotManager.Instance.All, ct).ConfigureAwait(false);
					}

					Log.Recovered(key);
				} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
					throw;
				} catch (Exception e) {
					if (Log.DebugOnChange(key, $"upkeep hiccup: {Log.Describe(e)}", Bot.Name)) {
						Log.StackToFile(e, Bot.Name);
					}
				}
			}

			if (!await Sleep(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false)) {
				return;
			}
		}
	}
}
