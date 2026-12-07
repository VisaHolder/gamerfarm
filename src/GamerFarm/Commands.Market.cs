using GamerFarm.Core;

namespace GamerFarm;

/// <summary>2.1.4: 'market raw' - one of the rebuilt market's own answers saved, masked, for checking by hand.</summary>
public static partial class Commands {
	/// <summary>
	/// 'market raw &lt;account&gt; listings|history|orders|billing': one read-only GET of that query, the answer masked into a
	/// file in the logs folder (<see cref="MarketRaw"/>); the reply is the file and its size, never the answer. Only at this
	/// PC or from the dashboard signed in with its password - not Steam chat, Telegram, Discord, an add-on or farm.gamer.mom.
	/// </summary>
	private static async Task<string> MarketCommandAsync(BotManager mgr, string[] rest, bool atThisPc) {
		const string Usage = "market raw <account> listings|history|orders|billing";

		if (!atThisPc) {
			return "'market' only works at this PC - in the gamer.farm window or its console, or the dashboard opened on this PC (or signed in with its password)";
		}

		if ((rest.Length != 3) || !rest[0].Equals("raw", StringComparison.OrdinalIgnoreCase)) {
			return Usage;
		}

		if (mgr.Get(rest[1]) is not { } bot) {
			return $"no account called '{rest[1]}'";
		}

		if (!MarketRaw.Queries.ContainsKey(rest[2])) {
			return Usage;
		}

		if (!bot.IsOnline || !bot.Web.Ready) {
			return $"{bot.Name}: not logged in";
		}

		(string? path, long size, string? why) = await MarketRaw.SaveAsync(bot, rest[2], CancellationToken.None).ConfigureAwait(false);

		return path == null ? why ?? Usage : $"{path} ({size} bytes)";
	}
}
