/// <summary>
/// Issues #15-#18 (2026-12): Steam fields that arrive as a JSON number instead of a string, a wallet conversion past the int
/// range, and Unix times past year 9999 - each used to throw and turn a good answer into a failure.
/// </summary>
static class IssueChecks {
	public static void Run(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string SrcS(string rel) => File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "GamerFarm", rel)).Replace("\r\n", "\n");

		// #15: a sent offer whose id is a number is still sent, and a phone confirm with no readable id says so.
		string looting = SrcS("Core/Looting.cs");
		Check("#15: the offer id is read as a string or a number", looting.Contains("id.ValueKind == JsonValueKind.String ? id.GetString() : id.ToString()", StringComparison.Ordinal)
			&& !looting.Contains("id.GetString() ?? id.ToString()", StringComparison.Ordinal));
		Check("#15: a phone confirm with no readable id is 'confirm it in the Steam app', never 'sent'", looting.Contains("if (!haveId || !await bot.ConfirmMobileAsync(offerId", StringComparison.Ordinal));

		// #16: a numeric amount is read, not thrown on.
		using (System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse("""{"amount":3}""")) {
			Check("#16: a numeric inventory amount reads as its number", GamerFarm.Core.InventoryContents.Text(d.RootElement, "amount") == "3");
		}

		Check("#16: inventory value reads the amount either way", !SrcS("Core/InventoryValue.cs").Contains("q.GetString()", StringComparison.Ordinal));

		// #17: past the int range it caps instead of overflowing, and everyday values are unchanged.
		int big = GamerFarm.Core.WalletRate.ToWallet(82596, 26000);
		Check("#17: $825.96 in VND caps at the int limit", big == int.MaxValue, $"{big}");
		Check("#17: an everyday conversion is unchanged", GamerFarm.Core.WalletRate.ToWallet(150, 1.38) == 207, $"{GamerFarm.Core.WalletRate.ToWallet(150, 1.38)}");

		// #18: an absurd Unix time is clamped, none stays none.
		bool threw = false;
		DateTime? far = null;
		try {
			far = GamerFarm.Core.TradeOffers.When(long.MaxValue);
		} catch (ArgumentOutOfRangeException) {
			threw = true;
		}

		Check("#18: an absurd time doesn't throw - it's the last second of year 9999", !threw && far is { Year: 9999 });
		Check("#18: no time stays no time, a real one reads right", (GamerFarm.Core.TradeOffers.When(0) == null) && (GamerFarm.Core.TradeOffers.When(1765000000) is { Year: 2025 }));
	}
}
