using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using GamerFarm;
using GamerFarm.Core;

/// <summary>
/// 2.3.0: Confirm and Deny buttons in Telegram and Discord alerts. Fake Telegram and Discord payloads, a fake confirm and
/// a pretend Bot API - nothing reaches the network or Steam.
/// </summary>
static class ChatButtonChecks {
	/// <summary>Notes every request and answers 200 with an empty JSON object.</summary>
	private sealed class Recorder : HttpMessageHandler {
		public List<(string Method, string Url, string Body)> Seen { get; } = [];

		/// <summary>What each request is answered with (200 unless told otherwise) and the body that goes with it.</summary>
		public Func<HttpRequestMessage, (HttpStatusCode Status, string Body)>? Answer { get; set; }

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
			string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);

			lock (Seen) {
				Seen.Add((request.Method.Method, request.RequestUri?.ToString() ?? "", body));
			}

			(HttpStatusCode status, string answer) = Answer?.Invoke(request) ?? (HttpStatusCode.OK, "{\"ok\":true,\"result\":true}");

			return new HttpResponseMessage(status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
		}
	}

	private static JsonElement Json(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement.Clone();

	/// <summary>A Telegram callback_query as the Bot API sends it.</summary>
	private static JsonElement TelegramPress(string data, long from, long chat, string type = "private", long messageId = 55) => Json(new {
		id = "cq-1",
		from = new { id = from, is_bot = false, first_name = "Owner" },
		message = new { message_id = messageId, chat = new { id = chat, type }, text = "farm1 - waiting to be confirmed:" },
		data
	});

	/// <summary>A Discord MESSAGE_COMPONENT interaction (type 3) in a private chat.</summary>
	private static JsonElement DiscordPress(string customId, string userId) => Json(new {
		id = "int-1",
		token = "reply-token",
		application_id = "app-1",
		type = 3,
		user = new { id = userId, username = "owner" },
		message = new { id = "msg-1", content = "**farm1 - waiting to be confirmed:**" },
		data = new { custom_id = customId, component_type = 2 }
	});

	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		Type notifier = typeof(Notifier);
		FieldInfo httpF = notifier.GetField("Http", BindingFlags.NonPublic | BindingFlags.Static)!;
		object? httpBefore = httpF.GetValue(null);
		GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
		Func<DateTime> realClock = ChatButtons.Clock;
		DateTime now = new(2026, 12, 25, 14, 0, 0, DateTimeKind.Utc);

		int calls = 0;
		Commands.ConfirmOutcome next = Commands.ConfirmOutcome.Done;
		TaskCompletionSource? hold = null;
		List<(string Account, ulong Id, ulong Nonce, bool Accept)> acted = [];

		async Task<(Commands.ConfirmOutcome, string)> Fake(string account, ulong id, ulong nonce, bool accept) {
			Interlocked.Increment(ref calls);

			lock (acted) {
				acted.Add((account, id, nonce, accept));
			}

			if (hold != null) {
				await hold.Task;
			}

			return (next, next == Commands.ConfirmOutcome.Done ? $"{account}: confirmed Trade Offer" : next == Commands.ConfirmOutcome.SteamError ? $"{account}: Steam didn't take it - try again" : $"{account}: that one is gone");
		}

		static string Plain(string s) => s;

		try {
			ChatButtons.Clear();
			ChatButtons.Clock = () => now;

			// ── the token in the button ──
			string token = ChatButtons.Issue("farm1", 111, 9001)!;
			string yes = ChatButtons.Data(true, token), no = ChatButtons.Data(false, token);
			Check("chat buttons: a button's data is a short token, far under Telegram's 64 bytes - never the account or the confirmation",
				(Encoding.UTF8.GetByteCount(yes) <= 64) && (Encoding.UTF8.GetByteCount(no) <= 64) && !yes.Contains("farm1", StringComparison.Ordinal) && !yes.Contains("111", StringComparison.Ordinal), yes);
			Check("chat buttons: confirm and deny read back from the data",
				ChatButtons.TryParse(yes, out bool a1, out string t1) && a1 && (t1 == token) && ChatButtons.TryParse(no, out bool a2, out string t2) && !a2 && (t2 == token));
			Check("chat buttons: somebody else's button data isn't ours", !ChatButtons.IsOurs("vote:up") && !ChatButtons.IsOurs("") && !ChatButtons.IsOurs(null) && !ChatButtons.IsOurs("gf:c:"));
			Check("chat buttons: a confirmation is offered once - the next alert doesn't send it again", ChatButtons.Issue("farm1", 111, 9001) == null);
			Check("chat buttons: two tokens are never the same", ChatButtons.Issue("farm1", 112, 1) is { } other && (other != token));

			string keyboard = JsonSerializer.Serialize(Notifier.TelegramKeyboard(token));
			Check("chat buttons: Telegram gets an inline keyboard with Confirm and Deny",
				keyboard.Contains("\"inline_keyboard\"", StringComparison.Ordinal) && keyboard.Contains(yes, StringComparison.Ordinal) && keyboard.Contains(no, StringComparison.Ordinal), keyboard);
			string components = JsonSerializer.Serialize(Notifier.DiscordButtons(token));
			Check("chat buttons: Discord gets an action row with a green Confirm and a red Deny",
				components.Contains("\"type\":1", StringComparison.Ordinal) && components.Contains("\"style\":3", StringComparison.Ordinal) && components.Contains("\"style\":4", StringComparison.Ordinal)
				&& components.Contains(yes, StringComparison.Ordinal), components);

			// ── who may press: the existing check, fake Telegram payloads ──
			Check("chat buttons: Telegram - the connected person in the connected private chat may press",
				Notifier.TelegramPressAllowed(TelegramPress(yes, 777, 777), "777", commandsOn: true));
			Check("chat buttons: Telegram - someone else may not",
				!Notifier.TelegramPressAllowed(TelegramPress(yes, 888, 777), "777", commandsOn: true));
			Check("chat buttons: Telegram - a press in a group may not, even from the connected ID",
				!Notifier.TelegramPressAllowed(TelegramPress(yes, 777, -100777, "supergroup"), "777", commandsOn: true)
				&& !Notifier.TelegramPressAllowed(TelegramPress(yes, 777, -100777, "supergroup"), "-100777", commandsOn: true));
			Check("chat buttons: Telegram - nobody may with commands off", !Notifier.TelegramPressAllowed(TelegramPress(yes, 777, 777), "777", commandsOn: false));
			Check("chat buttons: buttons only go to a private Telegram chat", Notifier.PrivateChatId("777") && !Notifier.PrivateChatId("-100777") && !Notifier.PrivateChatId(""));

			// ── a press, start to end ──
			ChatButtons.Sent(token, "telegram", "<b>farm1 - waiting to be confirmed:</b>");
			ChatButtons.Press wrong = await ChatButtons.PressAsync("telegram", yes, allowed: false, on: true, Plain, Fake);
			Check("chat buttons: a wrong user's press does nothing and changes nothing", (wrong.Kind == ChatButtons.Kind.NotAllowed) && (calls == 0) && (wrong.Edited == null), wrong.Note);

			ChatButtons.Press off = await ChatButtons.PressAsync("telegram", yes, allowed: true, on: false, Plain, Fake);
			Check("chat buttons: with the setting off a press does nothing", (off.Kind == ChatButtons.Kind.Off) && (calls == 0));

			bool started = false;
			ChatButtons.Press done = await ChatButtons.PressAsync("telegram", yes, allowed: true, on: true, Plain, Fake, () => { started = true; return Task.CompletedTask; });
			Check("chat buttons: the owner's press confirms - once, the right confirmation, through the confirm itself",
				(done.Kind == ChatButtons.Kind.Done) && (calls == 1) && started && (acted[0] == ("farm1", 111UL, 9001UL, true)), $"{done.Kind} {calls}");
			Check("chat buttons: ...and the message says who and when, its buttons gone",
				(done.Edited?.StartsWith("<b>farm1 - waiting to be confirmed:</b>\n\n", StringComparison.Ordinal) == true)
				&& done.Edited.Contains("Confirmed by you at", StringComparison.Ordinal) && !done.KeepButtons, done.Edited ?? "");

			ChatButtons.Press again = await ChatButtons.PressAsync("telegram", no, allowed: true, on: true, Plain, Fake);
			Check("chat buttons: a used token can't be replayed - Deny after Confirm says what was done", (again.Kind == ChatButtons.Kind.AlreadyDone) && (calls == 1)
				&& again.Note.Contains("Confirmed by you at", StringComparison.Ordinal), again.Note);

			ChatButtons.Press fromDiscord = await ChatButtons.PressAsync("discord", yes, allowed: true, on: true, Plain, Fake);
			Check("chat buttons: pressed in Telegram, the same confirmation in Discord says it's done", (fromDiscord.Kind == ChatButtons.Kind.AlreadyDone) && (calls == 1) && !fromDiscord.KeepButtons);

			ChatButtons.Press madeUp = await ChatButtons.PressAsync("telegram", ChatButtons.Data(true, "AAAAAAAAAAAAAAAA"), allowed: true, on: true, Plain, Fake);
			Check("chat buttons: an unknown token does nothing", (madeUp.Kind == ChatButtons.Kind.Unknown) && (calls == 1) && madeUp.Note.Contains("/confirmations", StringComparison.Ordinal));

			// Expired: a day and a bit later.
			string old = ChatButtons.Issue("farm1", 200, 2)!;
			now = now.AddHours(25);
			ChatButtons.Press late = await ChatButtons.PressAsync("telegram", ChatButtons.Data(true, old), allowed: true, on: true, Plain, Fake);
			Check("chat buttons: an expired token does nothing", (late.Kind == ChatButtons.Kind.Unknown) && (calls == 1), late.Kind.ToString());
			Check("chat buttons: ...and once its day is over the confirmation may be offered again", ChatButtons.Issue("farm1", 200, 2) != null);

			// Two quick presses: the first is still with Steam when the second comes.
			string quick = ChatButtons.Issue("farm1", 300, 3)!;
			hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			int before = calls;
			Task<ChatButtons.Press> first = ChatButtons.PressAsync("telegram", ChatButtons.Data(true, quick), allowed: true, on: true, Plain, Fake);
			ChatButtons.Press second = await ChatButtons.PressAsync("telegram", ChatButtons.Data(true, quick), allowed: true, on: true, Plain, Fake);
			hold.SetResult();
			hold = null;
			ChatButtons.Press firstDone = await first;
			Check("chat buttons: two quick presses do it once - the second is told it's under way",
				(second.Kind == ChatButtons.Kind.Busy) && (firstDone.Kind == ChatButtons.Kind.Done) && (calls == before + 1), $"{second.Kind} {firstDone.Kind} {calls - before}");

			// Gone: handled in the Steam app first.
			string gone = ChatButtons.Issue("farm1", 400, 4)!;
			ChatButtons.Sent(gone, "telegram", "msg");
			next = Commands.ConfirmOutcome.Gone;
			ChatButtons.Press g = await ChatButtons.PressAsync("telegram", ChatButtons.Data(false, gone), allowed: true, on: true, Plain, Fake);
			Check("chat buttons: a confirmation already handled elsewhere says so, its buttons gone",
				(g.Kind == ChatButtons.Kind.Gone) && (g.Edited?.Contains("Already gone", StringComparison.Ordinal) == true) && !g.KeepButtons, g.Edited ?? "");

			// Steam error: nothing happened, so the same button works again.
			string flaky = ChatButtons.Issue("farm1", 500, 5)!;
			ChatButtons.Sent(flaky, "telegram", "msg");
			next = Commands.ConfirmOutcome.SteamError;
			before = calls;
			ChatButtons.Press err = await ChatButtons.PressAsync("telegram", ChatButtons.Data(true, flaky), allowed: true, on: true, Plain, Fake);
			next = Commands.ConfirmOutcome.Done;
			ChatButtons.Press retry = await ChatButtons.PressAsync("telegram", ChatButtons.Data(true, flaky), allowed: true, on: true, Plain, Fake);
			Check("chat buttons: a Steam error keeps the buttons and says so; pressing again tries again",
				(err.Kind == ChatButtons.Kind.SteamError) && err.KeepButtons && (err.Edited?.Contains("Steam didn't take it", StringComparison.Ordinal) == true)
				&& (retry.Kind == ChatButtons.Kind.Done) && (calls == before + 2), $"{err.Kind} {retry.Kind}");

			// ── the confirm a press runs is the typed one's ──
			Confirmations.Item item = new(700, 7, 0, Confirmations.Trade, "Trade Offer", "with Bob", ["You give: 1 card"], "", 0);
			Confirmations.Item stranger = new(701, 8, 0, Confirmations.Trade, "Trade Offer", "with Eve", [], "", 0);
			bool steamAsked = false;
			(Commands.ConfirmOutcome o1, string s1) = await Commands.SettleConfirmationsAsync("farm1", [stranger], [], true, _ => { steamAsked = true; return Task.FromResult(true); });
			Check("chat buttons: confirm itself - gone from the list, Steam isn't asked", (o1 == Commands.ConfirmOutcome.Gone) && !steamAsked, s1);
			(Commands.ConfirmOutcome o2, _) = await Commands.SettleConfirmationsAsync("farm1", [item], [item], true, _ => Task.FromResult(false));
			Check("chat buttons: confirm itself - Steam refusing is a Steam error", o2 == Commands.ConfirmOutcome.SteamError);
			IReadOnlyList<Confirmations.Item>? sent = null;
			(Commands.ConfirmOutcome o3, string s3) = await Commands.SettleConfirmationsAsync("farm1", [item, stranger], [item], true, p => { sent = p; return Task.FromResult(true); });
			Check("chat buttons: confirm itself - only the picked one goes to Steam", (o3 == Commands.ConfirmOutcome.Done) && (sent?.Count == 1) && (sent[0].Id == 700) && s3.Contains("farm1", StringComparison.Ordinal), s3);

			string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm");
			string commandsSrc = File.ReadAllText(Path.Combine(src, "Commands.cs"));
			Check("chat buttons: typed confirm and deny end in the same code a press does",
				commandsSrc.Contains("return (await SettleConfirmationsAsync(bot.Name, items, picked, accept, p => Confirmations.ActAsync(bot, p, accept)).ConfigureAwait(false)).Text;", StringComparison.Ordinal)
				&& commandsSrc.Contains("return await SettleConfirmationsAsync(bot.Name, items, picked, accept, p => Confirmations.ActAsync(bot, p, accept, ct)).ConfigureAwait(false);", StringComparison.Ordinal));

			// ── which alerts get buttons ──
			string all = string.Join("\n", Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.EndsWith("ConfirmButtons.cs", StringComparison.Ordinal)).Select(File.ReadAllText));
			List<string> missing = [.. Notifier.ConfirmAlerts.Where(s => !all.Contains("\"" + s + "\"", StringComparison.Ordinal))];
			Check("chat buttons: every alert sentence they listen for is still one the app says", missing.Count == 0, string.Join(" | ", missing));
			Check("chat buttons: only trades and market listings get buttons, never an account change",
				Notifier.ButtonKind(Confirmations.Trade) && Notifier.ButtonKind(Confirmations.MarketListing) && Notifier.ButtonKind(Confirmations.MarketPriceChange) && !Notifier.ButtonKind(5) && !Notifier.ButtonKind(6));
			Check("chat buttons: the Telegram listener asks for button presses too",
				File.ReadAllText(Path.Combine(src, "Core", "TelegramCommands.cs")).Contains("allowed_updates=%5B%22message%22%2C%22callback_query%22%5D", StringComparison.Ordinal));
			Check("chat buttons: the setting is there and on by default",
				new GamerFarm.Config.GlobalConfig().ChatConfirmButtons && GamerFarm.Config.Settings.Global.Any(static d => d.Name == "ChatConfirmButtons"));
			string html = Notifier.ButtonHtml("farm<1>", item);
			Check("chat buttons: the message names the account and what's waiting, made safe for Telegram",
				html.Contains("farm&lt;1&gt;", StringComparison.Ordinal) && html.Contains("Trade Offer with Bob", StringComparison.Ordinal) && html.Contains("You give: 1 card", StringComparison.Ordinal), html);

			// ── Telegram end to end: a fake callback_query, a pretend Bot API ──
			Recorder api = new();
			httpF.SetValue(null, new HttpClient(api));
			GamerFarm.Config.Live.Global = new GamerFarm.Config.GlobalConfig {
				WebEnabled = false, TelegramBotToken = "123456:checks-token", TelegramChatId = "777", TelegramCommands = true,
				DiscordOwnerId = "42", DiscordCommands = true
			};
			Notifier.PressAct = (account, id, nonce, accept, _) => Fake(account, id, nonce, accept);
			now = now.AddHours(1);
			string tg = ChatButtons.Issue("farm1", 800, 8)!;
			ChatButtons.Sent(tg, "telegram", "<b>farm1 - waiting to be confirmed:</b>");
			before = calls;

			await Notifier.OnTelegramPressAsync(TelegramPress(ChatButtons.Data(true, tg), 888, 777), null, CancellationToken.None);
			Check("chat buttons: Telegram - a stranger's press is answered with a pop-up and nothing else",
				(calls == before) && (api.Seen.Count == 1) && api.Seen[0].Url.EndsWith("/answerCallbackQuery", StringComparison.Ordinal)
				&& api.Seen[0].Body.Contains("\"show_alert\":true", StringComparison.Ordinal), string.Join(" | ", api.Seen.Select(static s => s.Url)));

			api.Seen.Clear();
			await Notifier.OnTelegramPressAsync(TelegramPress(ChatButtons.Data(true, tg), 777, 777), null, CancellationToken.None);
			Check("chat buttons: Telegram - the owner's press is answered at once, then the message edited to the result with no buttons",
				(calls == before + 1) && (api.Seen.Count == 2) && api.Seen[0].Url.EndsWith("/answerCallbackQuery", StringComparison.Ordinal)
				&& api.Seen[1].Url.EndsWith("/editMessageText", StringComparison.Ordinal) && api.Seen[1].Body.Contains("Confirmed by you at", StringComparison.Ordinal)
				&& api.Seen[1].Body.Contains("\"inline_keyboard\":[]", StringComparison.Ordinal) && api.Seen[1].Body.Contains("\"message_id\":55", StringComparison.Ordinal),
				string.Join(" | ", api.Seen.Select(static s => s.Url + " " + s.Body)));

			api.Seen.Clear();
			await Notifier.OnTelegramPressAsync(TelegramPress(ChatButtons.Data(true, "BBBBBBBBBBBBBBBB"), 777, 777), null, CancellationToken.None);
			Check("chat buttons: Telegram - an expired button says so and loses its buttons",
				(calls == before + 1) && api.Seen.Any(static s => s.Url.EndsWith("/answerCallbackQuery", StringComparison.Ordinal) && s.Body.Contains("/confirmations", StringComparison.Ordinal))
				&& api.Seen.Any(static s => s.Url.EndsWith("/editMessageReplyMarkup", StringComparison.Ordinal)), string.Join(" | ", api.Seen.Select(static s => s.Url)));

			// ── Discord end to end: a fake interaction ──
			string dc = ChatButtons.Issue("farm1", 900, 9)!;
			ChatButtons.Sent(dc, "discord", "**farm1 - waiting to be confirmed:**");
			api.Seen.Clear();
			await Notifier.OnDiscordPressAsync(DiscordPress(ChatButtons.Data(false, dc), "99"), null, CancellationToken.None);
			Check("chat buttons: Discord - a stranger's press gets a private note and does nothing",
				(calls == before + 1) && (api.Seen.Count == 1) && api.Seen[0].Body.Contains("\"type\":4", StringComparison.Ordinal) && api.Seen[0].Body.Contains("\"flags\":64", StringComparison.Ordinal),
				string.Join(" | ", api.Seen.Select(static s => s.Body)));

			api.Seen.Clear();
			await Notifier.OnDiscordPressAsync(DiscordPress(ChatButtons.Data(false, dc), "42"), null, CancellationToken.None);
			Check("chat buttons: Discord - the owner's Deny runs, then the message is edited to the result with no buttons",
				(calls == before + 2) && (acted[^1] == ("farm1", 900UL, 9UL, false)) && (api.Seen.Count == 2)
				&& api.Seen[0].Url.EndsWith("/interactions/int-1/reply-token/callback", StringComparison.Ordinal) && api.Seen[0].Body.Contains("\"type\":6", StringComparison.Ordinal)
				&& (api.Seen[1].Method == "PATCH") && api.Seen[1].Url.EndsWith("/webhooks/app-1/reply-token/messages/@original", StringComparison.Ordinal)
				&& api.Seen[1].Body.Contains("Denied by you at", StringComparison.Ordinal) && api.Seen[1].Body.Contains("\"components\":[]", StringComparison.Ordinal),
				string.Join(" | ", api.Seen.Select(static s => s.Method + " " + s.Url + " " + s.Body)));

			api.Seen.Clear();
			await Notifier.OnDiscordPressAsync(DiscordPress(ChatButtons.Data(true, dc), "42"), null, CancellationToken.None);
			Check("chat buttons: Discord - a second press updates the message to what the first did, and runs nothing",
				(calls == before + 2) && (api.Seen.Count == 1) && api.Seen[0].Body.Contains("\"type\":7", StringComparison.Ordinal) && api.Seen[0].Body.Contains("Denied by you at", StringComparison.Ordinal),
				string.Join(" | ", api.Seen.Select(static s => s.Body)));

			// ── only the ones sent get a token; a send no chat took is offered again ──
			Notifier.TelegramButtonGap = TimeSpan.Zero;
			List<Confirmations.Item> seven = [.. Enumerable.Range(1, 7).Select(static n => new Confirmations.Item((ulong) (1000 + n), (ulong) n, 0, Confirmations.Trade, "Trade Offer", $"number {n}", [], "", 0)),
				new Confirmations.Item(1999, 99, 0, 5, "Account details", "new phone", [], "", 0)];
			int Sends() => api.Seen.Count(static r => r.Url.EndsWith("/sendMessage", StringComparison.Ordinal));
			api.Seen.Clear();
			await Notifier.OfferButtonsAsync("farm2", seven, telegram: true, discord: false, CancellationToken.None);
			Check("chat buttons: seven waiting - five sent with buttons and a line for the other two",
				(Sends() == 6) && Enumerable.Range(1, 5).All(static n => ChatButtons.IsOffered("farm2", (ulong) (1000 + n)))
				&& !ChatButtons.IsOffered("farm2", 1006) && !ChatButtons.IsOffered("farm2", 1007)
				&& api.Seen[^1].Body.Contains("2 more", StringComparison.Ordinal) && !ChatButtons.IsOffered("farm2", 1999),
				$"{Sends()} sent | {api.Seen.LastOrDefault().Body}");
			api.Seen.Clear();
			await Notifier.OfferButtonsAsync("farm2", seven, telegram: true, discord: false, CancellationToken.None);
			Check("chat buttons: ...and numbers six and seven get theirs at the next alert, the first five not again",
				(Sends() == 2) && ChatButtons.IsOffered("farm2", 1006) && ChatButtons.IsOffered("farm2", 1007), $"{Sends()} sent");
			Check("chat buttons: an account change never gets buttons", !ChatButtons.IsOffered("farm2", 1999) && !api.Seen.Any(static r => r.Body.Contains("new phone", StringComparison.Ordinal)));

			List<Confirmations.Item> two = [new(2001, 1, 0, Confirmations.Trade, "Trade Offer", "one", [], "", 0), new(2002, 2, 0, Confirmations.MarketListing, "Market Listing", "two", [], "", 0)];
			api.Answer = static _ => (HttpStatusCode.BadGateway, "{\"ok\":false,\"description\":\"Bad Gateway\"}");
			await Notifier.OfferButtonsAsync("farm3", two, telegram: true, discord: false, CancellationToken.None);
			Check("chat buttons: a send Telegram didn't take gives its token back", !ChatButtons.IsOffered("farm3", 2001) && !ChatButtons.IsOffered("farm3", 2002));
			api.Answer = null;
			api.Seen.Clear();
			await Notifier.OfferButtonsAsync("farm3", two, telegram: true, discord: false, CancellationToken.None);
			Check("chat buttons: ...so the next alert sends them", (Sends() == 2) && ChatButtons.IsOffered("farm3", 2001) && ChatButtons.IsOffered("farm3", 2002), $"{Sends()} sent");

			// ── Telegram's 429 waited out as it asks ──
			int tries = 0;
			api.Seen.Clear();
			api.Answer = _ => Interlocked.Increment(ref tries) == 1
				? (HttpStatusCode.TooManyRequests, "{\"ok\":false,\"error_code\":429,\"parameters\":{\"retry_after\":1}}")
				: (HttpStatusCode.OK, "{\"ok\":true}");
			System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
			bool took = await Notifier.QueueTelegramAsync("hello", null, CancellationToken.None);
			Check("chat buttons: a 429 is waited out for its retry_after, then sent", took && (tries == 2) && (waited.Elapsed >= TimeSpan.FromSeconds(0.9)), $"{tries} tries, {waited.Elapsed}");
			api.Answer = null;
			Check("chat buttons: retry_after is read from Telegram's answer and kept sensible",
				(Notifier.TelegramRetryAfter("{\"parameters\":{\"retry_after\":7}}") == TimeSpan.FromSeconds(7)) && (Notifier.TelegramRetryAfter("{\"parameters\":{\"retry_after\":900}}") == TimeSpan.FromSeconds(60))
				&& (Notifier.TelegramRetryAfter("not json") == TimeSpan.FromSeconds(3)));

			// Several accounts at once: one line, in the order given, every one sent.
			api.Seen.Clear();
			Notifier.TelegramButtonGap = TimeSpan.FromMilliseconds(50);
			bool[] all3 = await Task.WhenAll(Notifier.QueueTelegramAsync("a", null, CancellationToken.None), Notifier.QueueTelegramAsync("b", null, CancellationToken.None), Notifier.QueueTelegramAsync("c", null, CancellationToken.None));
			Check("chat buttons: messages from several accounts go one at a time down one line", all3.All(static b => b) && (Sends() == 3)
				&& api.Seen.Select(static r => JsonDocument.Parse(r.Body).RootElement.GetProperty("text").GetString()).SequenceEqual(["a", "b", "c"]));

			// ── a Published listener that throws doesn't stop the buttons hearing it ──
			List<string> heard = [];
			Action<GamerFarm.Topic, string, string> boom = static (_, _, _) => throw new InvalidOperationException("old listener broke");
			Action<GamerFarm.Topic, string, Said> listen = (_, _, said) => heard.Add(said.English);
			Log.Published += boom;
			Log.PublishedSaid += listen;

			try {
				Log.Publish(GamerFarm.Topic.Trades, "farm1", new Said("offer sent · confirm it in the Steam app"));
			} finally {
				Log.Published -= boom;
				Log.PublishedSaid -= listen;
			}

			Check("chat buttons: an old listener throwing doesn't stop the alert reaching the buttons", heard.SequenceEqual(["offer sent · confirm it in the Steam app"]), string.Join(" | ", heard));
		} finally {
			Notifier.TelegramButtonGap = TimeSpan.FromSeconds(1);
			httpF.SetValue(null, httpBefore);
			GamerFarm.Config.Live.Global = realGlobal;
			Notifier.PressAct = null;
			ChatButtons.Clock = realClock;
			ChatButtons.Clear();
		}
	}
}
