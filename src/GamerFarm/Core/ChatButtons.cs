using System.Security.Cryptography;

namespace GamerFarm.Core;

/// <summary>
/// 2.3.0: the Confirm and Deny buttons under a confirmation in Telegram and Discord - which press means which
/// confirmation, and what a press answers.
///
/// A button carries a short random token, never the account or the confirmation itself (Telegram gives a button 64
/// bytes). The token is looked up here: one account, one confirmation id and its nonce. It works once - a second press,
/// or the same press arriving twice, is told what the first one did - and for <see cref="Life"/> at most. Kept in memory
/// only, so a restart ends every button sent before it. Telegram and Discord share the token of a confirmation they
/// both showed: pressed in one, the other says it's done.
///
/// What a press does is 'confirm' or 'deny' itself (<see cref="Commands.AnswerConfirmationByIdAsync"/>): the same fresh
/// list, the same "gone" and the same Steam answer.
/// </summary>
internal static class ChatButtons {
	/// <summary>How long a button works.</summary>
	public static readonly TimeSpan Life = TimeSpan.FromDays(1);

	/// <summary>Most buttons sent for one alert; the rest are a line pointing at /confirmations.</summary>
	public const int MostAtOnce = 5;

	/// <summary>The clock - a fake one in the checks.</summary>
	internal static Func<DateTime> Clock = static () => DateTime.UtcNow;

	private const string ConfirmPrefix = "gf:c:";
	private const string DenyPrefix = "gf:d:";

	internal enum State {
		Open,
		Busy,
		Done
	}

	internal sealed class Entry(string account, ulong id, ulong nonce, DateTime created) {
		public string Account { get; } = account;
		public ulong Id { get; } = id;
		public ulong Nonce { get; } = nonce;
		public DateTime Created { get; } = created;
		public State State { get; set; }

		/// <summary>The line the message ends with once it's done ("Confirmed by you at 14:02").</summary>
		public string Result { get; set; } = "";

		/// <summary>The message as each chat was sent it ("telegram": HTML, "discord": markdown), so it can be edited.</summary>
		public Dictionary<string, string> Texts { get; } = [];
	}

	private static readonly Lock Gate = new();
	private static readonly Dictionary<string, Entry> Tokens = new(StringComparer.Ordinal);

	/// <summary>The token already given to each confirmation (account and id), so it's offered once, not at every alert.</summary>
	private static readonly Dictionary<(string Account, ulong Id), string> Offered = [];

	/// <summary>
	/// The token for this confirmation - a new one, or the one it already has (null then: it was offered already).
	/// 12 random bytes as 16 letters and digits, so "gf:c:" and the token stay far under Telegram's 64 bytes.
	/// </summary>
	internal static string? Issue(string account, ulong id, ulong nonce) {
		lock (Gate) {
			Purge();

			if (Offered.ContainsKey((account.ToLowerInvariant(), id))) {
				return null;
			}

			string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).Replace('+', '-').Replace('/', '_');
			Tokens[token] = new Entry(account, id, nonce, Clock());
			Offered[(account.ToLowerInvariant(), id)] = token;

			return token;
		}
	}

	/// <summary>Has this confirmation had its buttons already (within their day)?</summary>
	internal static bool IsOffered(string account, ulong id) {
		lock (Gate) {
			Purge();

			return Offered.ContainsKey((account.ToLowerInvariant(), id));
		}
	}

	/// <summary>A token no chat was sent after all: gone, and its confirmation may be offered again at the next alert.</summary>
	internal static void Withdraw(string token) {
		lock (Gate) {
			if (Tokens.Remove(token, out Entry? e)) {
				Offered.Remove((e.Account.ToLowerInvariant(), e.Id));
			}
		}
	}

	/// <summary>Notes the message a chat was sent for this token, so the press can edit it.</summary>
	internal static void Sent(string token, string channel, string text) {
		lock (Gate) {
			if (Tokens.TryGetValue(token, out Entry? e)) {
				e.Texts[channel] = text;
			}
		}
	}

	/// <summary>What goes in the button: "gf:c:" (confirm) or "gf:d:" (deny), then the token.</summary>
	internal static string Data(bool accept, string token) => (accept ? ConfirmPrefix : DenyPrefix) + token;

	internal static bool TryParse(string? data, out bool accept, out string token) {
		accept = false;
		token = "";

		if (string.IsNullOrEmpty(data)) {
			return false;
		}

		if (data.StartsWith(ConfirmPrefix, StringComparison.Ordinal)) {
			accept = true;
			token = data[ConfirmPrefix.Length..];
		} else if (data.StartsWith(DenyPrefix, StringComparison.Ordinal)) {
			token = data[DenyPrefix.Length..];
		} else {
			return false;
		}

		return token.Length is > 0 and <= 32;
	}

	/// <summary>Is this one of ours at all? Another button (from another bot, or an old version) is left alone.</summary>
	internal static bool IsOurs(string? data) => TryParse(data, out _, out _);

	/// <summary>Tokens past their life go - a pressed one stays until then, so a late second press still hears what the first did.</summary>
	private static void Purge() {
		DateTime now = Clock();

		foreach ((string token, Entry e) in Tokens.Where(t => now - t.Value.Created > Life).ToList()) {
			// One still being done stays until it's done.
			if (e.State != State.Busy) {
				Tokens.Remove(token);
				Offered.Remove((e.Account.ToLowerInvariant(), e.Id));
			}
		}
	}

	/// <summary>Forgets every button - for the checks.</summary>
	internal static void Clear() {
		lock (Gate) {
			Tokens.Clear();
			Offered.Clear();
		}
	}

	internal enum Kind {
		/// <summary>Confirmed or denied now.</summary>
		Done,

		/// <summary>Not waiting any more: handled elsewhere (the Steam app, the dashboard, another press) or gone.</summary>
		Gone,

		/// <summary>Steam wouldn't list or take it. The buttons stay, to try again.</summary>
		SteamError,

		/// <summary>A press already being done - the second of two quick ones.</summary>
		Busy,

		/// <summary>Pressed before: what it did, again.</summary>
		AlreadyDone,

		/// <summary>No such token - made up, from before a restart, or past its day.</summary>
		Unknown,

		/// <summary>Someone other than the connected owner.</summary>
		NotAllowed,

		/// <summary>The buttons are switched off.</summary>
		Off
	}

	/// <summary>
	/// What a press answers: a short note for the person who pressed (Telegram's pop-up, Discord's private reply), the
	/// message's new text when it changes (null: left as it is), and whether its buttons stay.
	/// </summary>
	internal sealed record Press(Kind Kind, string Note, string? Edited, bool KeepButtons);

	/// <summary>
	/// A press. <paramref name="allowed"/> is the chat's own check (the connected chat or owner, commands on);
	/// <paramref name="escape"/> makes plain text safe in that chat's message (HTML or markdown); <paramref name="started"/>
	/// is called once, only when the press really goes ahead, before Steam is asked - the chat's "working on it";
	/// <paramref name="act"/> is the confirm or deny (account, id, nonce, accept).
	/// </summary>
	internal static async Task<Press> PressAsync(string channel, string? data, bool allowed, bool on, Func<string, string> escape,
		Func<string, ulong, ulong, bool, Task<(Commands.ConfirmOutcome Outcome, string Text)>> act, Func<Task>? started = null) {
		if (!allowed) {
			return new Press(Kind.NotAllowed, new Said("Only the owner of this gamer.farm can use these buttons.").ToString(), null, true);
		}

		if (!on) {
			return new Press(Kind.Off, new Said("The buttons are turned off in Settings. Send /confirmations instead.").ToString(), null, true);
		}

		Entry? entry;

		if (!TryParse(data, out bool accept, out string token)) {
			return Expired();
		}

		lock (Gate) {
			Purge();

			if (!Tokens.TryGetValue(token, out entry)) {
				return Expired();
			}

			switch (entry.State) {
				case State.Busy:
					return new Press(Kind.Busy, new Said("Already on it - one moment.").ToString(), null, true);
				case State.Done:
					return new Press(Kind.AlreadyDone, new Said("Already done: {0}", entry.Result).ToString(), EditedText(entry, channel, escape), false);
			}

			entry.State = State.Busy;
		}

		string at = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
		Commands.ConfirmOutcome outcome;
		string text;

		try {
			if (started != null) {
				await started().ConfigureAwait(false);
			}

			(outcome, text) = await act(entry.Account, entry.Id, entry.Nonce, accept).ConfigureAwait(false);
		} catch (Exception e) {
			// Never left "being done" for ever: a press that threw can be pressed again.
			lock (Gate) {
				entry.State = State.Open;
			}

			Log.Failed("chat buttons: a press", e);
			Log.StackToFile(e);

			string failed = new Said("that command failed: {0}", Log.Scrub(e.Message)).ToString();

			return new Press(Kind.SteamError, failed, Joined(entry, channel, escape, failed), true);
		}

		lock (Gate) {
			switch (outcome) {
				case Commands.ConfirmOutcome.Done:
					entry.State = State.Done;
					entry.Result = (accept ? new Said("Confirmed by you at {0}", at) : new Said("Denied by you at {0}", at)).ToString();

					return new Press(Kind.Done, text, EditedText(entry, channel, escape), false);
				case Commands.ConfirmOutcome.SteamError:
					// Nothing happened: the same button may be pressed again.
					entry.State = State.Open;
					string error = new Said("Not done at {0}: {1}", at, text).ToString();

					return new Press(Kind.SteamError, text, Joined(entry, channel, escape, error), true);
				default:
					// Gone from the list, or the account itself is gone: nothing left for this button to do.
					entry.State = State.Done;
					entry.Result = new Said("Already gone - handled somewhere else or no longer waiting.").ToString();

					return new Press(Kind.Gone, entry.Result, EditedText(entry, channel, escape), false);
			}
		}

		static Press Expired() =>
			new(Kind.Unknown, new Said("This button has run out. Send /confirmations to see what's waiting.").ToString(), null, false);
	}

	/// <summary>The message as sent, then its result on a line of its own - null when this chat wasn't sent it (pressed from an old one).</summary>
	private static string? EditedText(Entry e, string channel, Func<string, string> escape) => Joined(e, channel, escape, e.Result);

	private static string? Joined(Entry e, string channel, Func<string, string> escape, string line) =>
		e.Texts.TryGetValue(channel, out string? sent) ? $"{sent}\n\n{escape(line)}" : null;
}
