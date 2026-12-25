using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace GamerFarm.Core;

/// <summary>
/// 2.3.0: Confirm and Deny buttons in Telegram and Discord, under each confirmation an alert is about.
///
/// An alert that says a trade or market listing waits for a confirmation (by its English sentence - see
/// <see cref="ConfirmAlerts"/>) is followed, a few seconds after it went out, by one message per confirmation waiting on
/// that account, each with a Confirm and a Deny button. Only for an account whose authenticator is in gamer.farm (else
/// there's nothing it could press), only trades and market listings (never an account change), and each confirmation
/// once. Telegram gets them in the connected private chat; Discord in a private chat with your own bot, as the webhook
/// that posts the alerts can't carry buttons that work.
///
/// A press is checked like a typed command - the connected chat, the connected Discord account, commands on - then runs
/// 'confirm' or 'deny' (<see cref="Commands.AnswerConfirmationByIdAsync"/>), and the message is edited to say how it
/// ended. Which press means what, and every answer, is <see cref="ChatButtons"/>.
/// </summary>
public static partial class Notifier {
	/// <summary>The alerts about a confirmation waiting, by their English sentence.</summary>
	internal static readonly HashSet<string> ConfirmAlerts = new(StringComparer.Ordinal) {
		"offer sent · confirm it in the Steam app",
		"offer {0} from {1} accepted · confirm it ('confirmations {2}')",
		"offer {0} from {1} accepted · confirm it on your phone",
		"card swap · confirm the offer to {0} on your phone",
		"card swap for an add-on · confirm the offer to {0} in the Steam app",
		"card swap for an add-on · offer to {0} left for you to confirm in the Steam app · {1}",
		"{0} market listing(s) to confirm in the Steam app",
		"{0} new market price(s) to confirm in the Steam app",
		"{0} market listing(s) on {1} waiting for your phone since {2} - confirm or cancel them in the Steam app",
		"{0} new market price(s) on {1} waiting for your phone since {2} - confirm or cancel them in the Steam app"
	};

	/// <summary>The kinds that get buttons: trades, market listings and new market prices. An account change never does.</summary>
	internal static bool ButtonKind(int type) => type is Confirmations.Trade or Confirmations.MarketListing or Confirmations.MarketPriceChange;

	/// <summary>Accounts whose confirmations are about to be read for buttons - one read per account at a time.</summary>
	private static readonly ConcurrentDictionary<string, byte> ButtonsComing = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The private chat with the Discord owner, once opened (owner ID, channel ID).</summary>
	private static (string Owner, string Channel) _dcDm = ("", "");

	/// <summary>The confirm or deny a press runs - a fake in the checks, else 'confirm' itself.</summary>
	internal static Func<string, ulong, ulong, bool, CancellationToken, Task<(Commands.ConfirmOutcome Outcome, string Text)>>? PressAct;

	/// <summary>A Telegram private chat's ID is the person's own and above zero; a group's is below.</summary>
	internal static bool PrivateChatId(string chatId) => long.TryParse(chatId, out long id) && (id > 0);

	private static bool TelegramButtonsReady => G.ChatConfirmButtons && HasTelegram && G.TelegramCommands && PrivateChatId(G.TelegramChatId);

	private static bool DiscordButtonsReady => G.ChatConfirmButtons && DiscordBotOnline && DiscordConnected && G.DiscordCommands;

	private static void OnConfirmAlert(Topic topic, string source, Said text) {
		if (!G.ChatConfirmButtons || !ConfirmAlerts.Contains(text.English) || !Wanted(topic)) {
			return;
		}

		bool telegram = TelegramButtonsReady && OnChannel(topic, "telegram");
		bool discord = DiscordButtonsReady && OnChannel(topic, "discord");

		if ((!telegram && !discord) || (_mgr?.Get(source) is not { CanConfirmTrades: true } bot) || !ButtonsComing.TryAdd(bot.Name, 0)) {
			return;
		}

		CancellationToken ct = _stop?.Token ?? CancellationToken.None;

		_ = Task.Run(async () => {
			try {
				// After the alert itself, which goes out once its batch window is over.
				await Task.Delay(BatchWindow + TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
				ButtonsComing.TryRemove(bot.Name, out _);
				await OfferButtonsAsync(bot, telegram, discord, ct).ConfigureAwait(false);
			} catch (OperationCanceledException) when (ct.IsCancellationRequested) {
				// closing
			} catch (Exception e) {
				Log.Failed("chat buttons: sending them", e, "telegram");

				if (e is not (HttpRequestException or TaskCanceledException)) {
					Log.StackToFile(e, "telegram");
				}
			} finally {
				ButtonsComing.TryRemove(bot.Name, out _);
			}
		}, CancellationToken.None);
	}

	/// <summary>A message with Confirm and Deny for each confirmation waiting on this account that hasn't had them yet.</summary>
	private static async Task OfferButtonsAsync(Bot bot, bool telegram, bool discord, CancellationToken ct) {
		(bool ok, string error, List<Confirmations.Item> items) = await Confirmations.ListAsync(bot, ct, fresh: true).ConfigureAwait(false);

		if (!ok) {
			Log.Debug($"chat buttons: couldn't read the confirmations to offer them - {error}", bot.Name);

			return;
		}

		await OfferButtonsAsync(bot.Name, items, telegram, discord, ct).ConfigureAwait(false);
	}

	/// <summary>
	/// The messages themselves, for a list just read. A token is given only to the ones sent now (the first
	/// <see cref="ChatButtons.MostAtOnce"/> not offered yet), so the rest get theirs at the next alert; and one that no chat
	/// took (Telegram down, Discord refusing private messages) gives its token back, so it's offered again too.
	/// </summary>
	internal static async Task OfferButtonsAsync(string account, List<Confirmations.Item> items, bool telegram, bool discord, CancellationToken ct) {
		List<Confirmations.Item> waiting = [.. items.Where(i => ButtonKind(i.Type) && !ChatButtons.IsOffered(account, i.Id))];

		foreach (Confirmations.Item item in waiting.Take(ChatButtons.MostAtOnce)) {
			if (ChatButtons.Issue(account, item.Id, item.Nonce) is not { } token) {
				continue;
			}

			bool sent = false;

			if (telegram) {
				string html = ButtonHtml(account, item);
				ChatButtons.Sent(token, "telegram", html);
				sent |= await QueueTelegramAsync(html, TelegramKeyboard(token), ct).ConfigureAwait(false);
			}

			if (discord) {
				string md = ButtonMarkdown(account, item);
				ChatButtons.Sent(token, "discord", md);
				sent |= await PostDiscordOwnerAsync(new { content = md, components = DiscordButtons(token), flags = SuppressEmbeds }, ct).ConfigureAwait(false);
			}

			if (!sent) {
				ChatButtons.Withdraw(token);
			}
		}

		if (waiting.Count > ChatButtons.MostAtOnce) {
			Said more = new Said("... and {0} more - send /confirmations {1}", waiting.Count - ChatButtons.MostAtOnce, account);

			if (telegram) {
				await QueueTelegramAsync(Html(more.ToString()), null, ct).ConfigureAwait(false);
			}

			if (discord) {
				await PostDiscordOwnerAsync(new { content = Md(more.ToString()) }, ct).ConfigureAwait(false);
			}
		}
	}

	// ── the Telegram line: one message at a time, a second apart ──
	/// <summary>How far apart button messages go to Telegram (none in the checks).</summary>
	internal static TimeSpan TelegramButtonGap = TimeSpan.FromSeconds(1);

	private static readonly ConcurrentQueue<(string Html, object? Markup, CancellationToken Ct, TaskCompletionSource<bool> Done)> TelegramButtonLine = new();
	private static int _telegramLineRunning;

	/// <summary>
	/// Several accounts alerting at once all put their messages in one line, sent about a second apart - Telegram allows a
	/// chat about one message a second and answers 429 past it. True once Telegram took it.
	/// </summary>
	internal static Task<bool> QueueTelegramAsync(string html, object? markup, CancellationToken ct) {
		TaskCompletionSource<bool> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TelegramButtonLine.Enqueue((html, markup, ct, done));
		StartTelegramLine();

		return done.Task;
	}

	private static void StartTelegramLine() {
		if (Interlocked.CompareExchange(ref _telegramLineRunning, 1, 0) != 0) {
			return;
		}

		_ = Task.Run(async () => {
			try {
				bool first = true;

				while (TelegramButtonLine.TryDequeue(out var next)) {
					if (!first && (TelegramButtonGap > TimeSpan.Zero)) {
						await Task.Delay(TelegramButtonGap, CancellationToken.None).ConfigureAwait(false);
					}

					first = false;
					bool ok;

					try {
						ok = !next.Ct.IsCancellationRequested && await SendTelegramButtonAsync(next.Html, next.Markup, next.Ct).ConfigureAwait(false);
					} catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException) {
						Log.Failed("telegram: sending a button message", e, "telegram");
						ok = false;
					}

					next.Done.TrySetResult(ok);
				}
			} finally {
				Volatile.Write(ref _telegramLineRunning, 0);

				// One put in the line just as this one ended is sent too.
				if (!TelegramButtonLine.IsEmpty) {
					StartTelegramLine();
				}
			}
		}, CancellationToken.None);
	}

	/// <summary>Telegram's "slow down" (429) waited out as it asks - its retry_after - up to three tries.</summary>
	private static async Task<bool> SendTelegramButtonAsync(string html, object? markup, CancellationToken ct) {
		Dictionary<string, object> payload = new() { ["chat_id"] = G.TelegramChatId, ["text"] = html, ["parse_mode"] = "HTML", ["disable_web_page_preview"] = true };

		if (markup != null) {
			payload["reply_markup"] = markup;
		}

		for (int attempt = 0; attempt < 3; attempt++) {
			using StringContent content = new(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
			using HttpResponseMessage r = await Http.PostAsync($"https://api.telegram.org/bot{G.TelegramBotToken}/sendMessage", content, ct).ConfigureAwait(false);

			if (r.IsSuccessStatusCode) {
				return true;
			}

			string body = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

			if (r.StatusCode != HttpStatusCode.TooManyRequests) {
				Log.Debug($"telegram: a button message got HTTP {(int) r.StatusCode} from {TelegramWhere("sendMessage")}{ErrorField(body, "description")}", "telegram");

				return false;
			}

			await Task.Delay(TelegramRetryAfter(body), ct).ConfigureAwait(false);
		}

		return false;
	}

	/// <summary>How long a Telegram 429 asked to wait: parameters.retry_after, 1 to 60 seconds.</summary>
	internal static TimeSpan TelegramRetryAfter(string body) {
		int wait = 3;

		try {
			using JsonDocument d = JsonDocument.Parse(body);

			if (d.RootElement.TryGetProperty("parameters", out JsonElement p) && p.TryGetProperty("retry_after", out JsonElement ra) && ra.TryGetInt32(out int s)) {
				wait = s;
			}
		} catch (JsonException) {
			// the default
		}

		return TimeSpan.FromSeconds(Math.Clamp(wait, 1, 60));
	}

	/// <summary>The lines saying what one confirmation is, as the 'confirmations' list shows it.</summary>
	private static List<string> ButtonLines(Confirmations.Item item) =>
		[$"{item.TypeName} {item.Headline}".Trim(), .. item.Summary.Where(static l => l.Length > 0).Take(8)];

	internal static string ButtonHtml(string account, Confirmations.Item item) =>
		$"<b>{Html(new Said("{0} - waiting to be confirmed:", account).ToString())}</b>\n" + string.Join('\n', ButtonLines(item).Select(Html));

	internal static string ButtonMarkdown(string account, Confirmations.Item item) =>
		$"**{Md(new Said("{0} - waiting to be confirmed:", account).ToString())}**\n" + string.Join('\n', ButtonLines(item).Select(Md));

	internal static object TelegramKeyboard(string token) => new {
		inline_keyboard = new[] {
			new object[] {
				new { text = new Said("Confirm").ToString(), callback_data = ChatButtons.Data(true, token) },
				new { text = new Said("Deny").ToString(), callback_data = ChatButtons.Data(false, token) }
			}
		}
	};

	/// <summary>An action row with a green Confirm (style 3) and a red Deny (style 4).</summary>
	internal static object[] DiscordButtons(string token) => [
		new {
			type = 1,
			components = new object[] {
				new { type = 2, style = 3, label = new Said("Confirm").ToString(), custom_id = ChatButtons.Data(true, token) },
				new { type = 2, style = 4, label = new Said("Deny").ToString(), custom_id = ChatButtons.Data(false, token) }
			}
		}
	];

	/// <summary>A message to the Discord owner in a private chat with the bot - the webhook's messages can't carry working buttons.</summary>
	private static async Task<bool> PostDiscordOwnerAsync(object message, CancellationToken ct) {
		string token = DiscordToken;
		string owner = G.DiscordOwnerId;

		if ((token.Length == 0) || (owner.Length == 0)) {
			return false;
		}

		if (_dcDm.Owner != owner) {
			(HttpStatusCode opened, string body) = await DiscordApiAsync(HttpMethod.Post, "/users/@me/channels", new { recipient_id = owner }, token, ct).ConfigureAwait(false);

			if ((int) opened >= 300) {
				Log.DebugOnChange("discord:dm", $"discord bot: opening a private chat for the buttons got HTTP {(int) opened}{ErrorField(body, "message")}", "discord");

				return false;
			}

			using JsonDocument d = JsonDocument.Parse(body);
			_dcDm = (owner, d.RootElement.GetProperty("id").GetString() ?? "");
		}

		(HttpStatusCode sent, string answer) = await DiscordApiAsync(HttpMethod.Post, $"/channels/{_dcDm.Channel}/messages", message, token, ct).ConfigureAwait(false);

		// 50007: the owner doesn't take private messages from the bot (no server in common, or turned off).
		if ((int) sent >= 300) {
			Log.DebugOnChange("discord:dm", $"discord bot: sending the buttons got HTTP {(int) sent}{ErrorField(answer, "message")}", "discord");

			return false;
		}

		Log.Recovered("discord:dm");

		return true;
	}

	private static Task<(Commands.ConfirmOutcome Outcome, string Text)> RunPress(string source, string account, ulong id, ulong nonce, bool accept, CancellationToken ct) {
		string line = $"{(accept ? "confirm" : "deny")} {account}";
		Log.Info(new Said("> {0} (pressed a button)", line), source);

		return Run();

		async Task<(Commands.ConfirmOutcome, string)> Run() {
			(Commands.ConfirmOutcome outcome, string text) = PressAct != null
				? await PressAct(account, id, nonce, accept, ct).ConfigureAwait(false)
				: _mgr == null
					? (Commands.ConfirmOutcome.SteamError, new Said("{0}: couldn't read the confirmations - {1}", account, "-").ToString())
					: await Commands.AnswerConfirmationByIdAsync(_mgr, account, id, nonce, accept, ct).ConfigureAwait(false);
			EchoToLog(line, text, source);

			return (outcome, text);
		}
	}

	// ── Telegram ────────────────────────────────────────────────────────────
	/// <summary>
	/// Whether a Telegram button press may count: commands on, pressed by the connected person, in the connected
	/// private chat - the same as a typed command (a group gets the alerts, never the say).
	/// </summary>
	internal static bool TelegramPressAllowed(JsonElement cq, string chatId, bool commandsOn) {
		if (!commandsOn || (chatId.Length == 0)) {
			return false;
		}

		string from = cq.TryGetProperty("from", out JsonElement f) && f.TryGetProperty("id", out JsonElement fid) ? fid.GetRawText() : "";

		if (!cq.TryGetProperty("message", out JsonElement m) || !m.TryGetProperty("chat", out JsonElement chat)) {
			return false;
		}

		string inChat = chat.TryGetProperty("id", out JsonElement cid) ? cid.GetRawText() : "";
		bool isPrivate = chat.TryGetProperty("type", out JsonElement ty) && (ty.GetString() == "private");

		return isPrivate && (from == chatId) && (inChat == chatId);
	}

	/// <summary>A Confirm or Deny pressed in Telegram: answered (the little pop-up) and the message edited to say how it ended.</summary>
	internal static async Task OnTelegramPressAsync(JsonElement cq, CommandLane.Slot? slot, CancellationToken ct) {
		string queryId = cq.TryGetProperty("id", out JsonElement qid) ? qid.GetString() ?? "" : "";
		string data = cq.TryGetProperty("data", out JsonElement dd) ? dd.GetString() ?? "" : "";
		string chatId = "";
		long messageId = 0;

		if (cq.TryGetProperty("message", out JsonElement m)) {
			chatId = m.TryGetProperty("chat", out JsonElement c) && c.TryGetProperty("id", out JsonElement cid) ? cid.GetRawText() : "";
			messageId = m.TryGetProperty("message_id", out JsonElement mid) && (mid.ValueKind == JsonValueKind.Number) ? mid.GetInt64() : 0;
		}

		bool allowed = TelegramPressAllowed(cq, G.TelegramChatId, G.TelegramCommands);

		if (!allowed) {
			Log.Debug("telegram: ignored a button pressed outside the connected chat", "telegram");
		}

		ChatButtons.TryParse(data, out _, out string token);
		bool answered = false;

		ChatButtons.Press p = await ChatButtons.PressAsync("telegram", data, allowed, G.ChatConfirmButtons, Html,
			(account, id, nonce, accept) => RunPress("telegram", account, id, nonce, accept, ct),
			async () => {
				answered = true;
				await TelegramCallAsync("answerCallbackQuery", new { callback_query_id = queryId, text = new Said("Working on it...").ToString() }, ct).ConfigureAwait(false);

				if (slot != null) {
					await slot.WaitTurnAsync().ConfigureAwait(false);
				}
			}).ConfigureAwait(false);

		if (!answered) {
			await TelegramCallAsync("answerCallbackQuery", new { callback_query_id = queryId, text = p.Note, show_alert = p.Kind is ChatButtons.Kind.NotAllowed or ChatButtons.Kind.Unknown or ChatButtons.Kind.Off }, ct).ConfigureAwait(false);
		}

		// A stranger's press changes nothing on the message - it isn't theirs.
		if (!allowed || (chatId.Length == 0) || (messageId == 0)) {
			return;
		}

		object markup = p.KeepButtons && (token.Length > 0) ? TelegramKeyboard(token) : new { inline_keyboard = Array.Empty<object>() };

		if (p.Edited != null) {
			await TelegramCallAsync("editMessageText", new { chat_id = chatId, message_id = messageId, text = p.Edited, parse_mode = "HTML", disable_web_page_preview = true, reply_markup = markup }, ct).ConfigureAwait(false);
		} else if (!p.KeepButtons) {
			await TelegramCallAsync("editMessageReplyMarkup", new { chat_id = chatId, message_id = messageId, reply_markup = markup }, ct).ConfigureAwait(false);
		}
	}

	/// <summary>One call to the Bot API whose answer only matters when it's refused (then it's written down).</summary>
	private static async Task TelegramCallAsync(string method, object payload, CancellationToken ct) {
		using StringContent content = new(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

		try {
			using HttpResponseMessage r = await Http.PostAsync($"https://api.telegram.org/bot{G.TelegramBotToken}/{method}", content, ct).ConfigureAwait(false);

			if (!r.IsSuccessStatusCode) {
				string body = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
				Log.Debug($"telegram: a button's {method} got HTTP {(int) r.StatusCode} from {TelegramWhere(method)}{ErrorField(body, "description")}", "telegram");
			}
		} catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) {
			Log.Failed($"telegram: a button's {method}", e, "telegram");
		}
	}

	// ── Discord ─────────────────────────────────────────────────────────────
	/// <summary>A Confirm or Deny pressed in Discord (interaction type 3), checked by the same gate as the / commands.</summary>
	internal static async Task OnDiscordPressAsync(JsonElement d, CommandLane.Slot? slot, CancellationToken ct) {
		string id = Str(d, "id");
		string replyToken = Str(d, "token");
		string appId = Str(d, "application_id");
		JsonElement user = d.TryGetProperty("member", out JsonElement member) && member.TryGetProperty("user", out JsonElement mu) ? mu
			: d.TryGetProperty("user", out JsonElement u) ? u : default;
		string userId = Str(user, "id");
		string data = d.TryGetProperty("data", out JsonElement dt) ? Str(dt, "custom_id") : "";
		string original = d.TryGetProperty("message", out JsonElement msg) ? Str(msg, "content") : "";

		bool allowed = G.DiscordCommands && (DiscordGate("confirm", userId, G.DiscordOwnerId) == DiscordAsk.Run);

		if (!allowed) {
			Log.Debug("discord bot: ignored a button pressed by someone who isn't the connected Discord account", "discord");
		}

		ChatButtons.TryParse(data, out _, out string token);
		bool deferred = false;

		ChatButtons.Press p = await ChatButtons.PressAsync("discord", data, allowed, G.ChatConfirmButtons, Md,
			(account, cid, nonce, accept) => RunPress("discord", account, cid, nonce, accept, ct),
			async () => {
				// Discord wants an answer within three seconds: "the message will change" now, the change when it's done.
				deferred = true;
				await DiscordApiAsync(HttpMethod.Post, $"/interactions/{id}/{replyToken}/callback", new { type = 6 }, null, ct).ConfigureAwait(false);

				if (slot != null) {
					await slot.WaitTurnAsync().ConfigureAwait(false);
				}
			}).ConfigureAwait(false);

		object[] components = p.KeepButtons && (token.Length > 0) ? DiscordButtons(token) : [];

		if (deferred) {
			if ((p.Edited != null) || !p.KeepButtons) {
				(HttpStatusCode s, string body) = await DiscordApiAsync(HttpMethod.Patch, $"/webhooks/{appId}/{replyToken}/messages/@original",
					p.Edited != null ? new { content = p.Edited, components } : (object) new { components }, null, ct).ConfigureAwait(false);

				if ((int) s >= 300) {
					Log.Debug($"discord bot: editing a button's message got HTTP {(int) s}{ErrorField(body, "message")}", "discord");
				}
			}

			return;
		}

		// Not gone ahead: a stranger, a second quick press or the buttons off get a private note; a used or run-out
		// button loses its buttons and says why on the message.
		(HttpStatusCode status, string refused) = allowed && !p.KeepButtons
			? await DiscordApiAsync(HttpMethod.Post, $"/interactions/{id}/{replyToken}/callback",
				new { type = 7, data = new { content = p.Edited ?? $"{original}\n\n{Md(p.Note)}".Trim(), components } }, null, ct).ConfigureAwait(false)
			: await DiscordApiAsync(HttpMethod.Post, $"/interactions/{id}/{replyToken}/callback",
				new { type = 4, data = new { content = p.Note, flags = Ephemeral } }, null, ct).ConfigureAwait(false);

		if ((int) status >= 300) {
			Log.Debug($"discord bot: answering a button got HTTP {(int) status}{ErrorField(refused, "message")}", "discord");
		}

		static string Str(JsonElement e, string name) =>
			(e.ValueKind == JsonValueKind.Object) && e.TryGetProperty(name, out JsonElement v) && (v.ValueKind == JsonValueKind.String) ? v.GetString() ?? "" : "";
	}
}
