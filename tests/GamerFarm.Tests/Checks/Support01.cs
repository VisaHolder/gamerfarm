using System.Collections;
using System.Reflection;
using GamerFarm;

/// <summary>A module that notes whether the account still had its sign-in time when it was stopped.</summary>
sealed class RaceProbeModule(GamerFarm.Core.Bot bot) : GamerFarm.Core.IBotModule {
	public bool? SawSignIn { get; set; }
	public string Name => "race-probe";
	public string Status => "";
	public Task StartAsync() => Task.CompletedTask;

	public Task StopAsync() {
		SawSignIn = bot.OnlineSince != null;
		return Task.CompletedTask;
	}
}

/// <summary>A pretend gamer.mom for the user count checks: answers however it's told and notes what it was sent. Nothing reaches the network.</summary>
sealed class FakePing(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler {
	public int Calls { get; private set; }
	public string Method { get; private set; } = "";
	public string Url { get; private set; } = "";
	public string ContentType { get; private set; } = "";
	public string UserAgent { get; private set; } = "";
	public string Body { get; private set; } = "";

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
		Calls++;
		Method = request.Method.Method;
		Url = request.RequestUri?.ToString() ?? "";
		ContentType = request.Content?.Headers.ContentType?.ToString() ?? "";
		UserAgent = request.Headers.UserAgent.ToString();
		Body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);

		return await answer(request, ct);
	}
}

/// <summary>A Steam that is slow to answer: every request waits until let go, then fails. Nothing reaches the network.</summary>
sealed class HoldHandler : HttpMessageHandler {
	private readonly TaskCompletionSource _go = new(TaskCreationOptions.RunContinuationsAsynchronously);

	/// <summary>Every address asked for, in order.</summary>
	public List<string> Asked { get; } = [];

	public void Release() => _go.TrySetResult();

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
		lock (Asked) {
			Asked.Add(request.RequestUri?.ToString() ?? "");
		}

		await _go.Task.WaitAsync(ct);

		return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable) { Content = new StringContent("") };
	}
}

/// <summary>SelfUpdate.RunsOn, called straight: whether a program's first bytes run on a kind of computer (null: no program).</summary>
delegate bool? RunsOnCheck(ReadOnlySpan<byte> head, string rid, string name);

/// <summary>
/// A pretend gamer.farm for 'update file' and the updater, for any kind of computer as a release names it (win-x64,
/// linux-arm64, osx-x64): the program with just enough of a real start for SelfUpdate.LookInZipFor to know whose it is -
/// Linux's ELF with its machine at byte 18, a Mac's Mach-O with its CPU after the magic number - and gamerFarm.dll, where
/// the version is read from on every kind of computer. Windows is told by the zip's name, so its program is only "MZ".
/// </summary>
static class FakeProgram {
	public const uint Intel = 0x01000007, AppleSilicon = 0x0100000C;

	/// <summary>This machine, the way the release names its zip.</summary>
	public static string Here => GamerFarm.Core.Platform.ReleaseRid;

	public static string ExeFor(string rid) => rid.StartsWith("win-", StringComparison.Ordinal) ? "gamerFarm.exe" : "gamerFarm";

	/// <summary>The program's first bytes for <paramref name="rid"/>.</summary>
	public static byte[] For(string rid) {
		string arch = rid[(rid.IndexOf('-') + 1)..];

		if (rid.StartsWith("win-", StringComparison.Ordinal)) {
			return "MZ program"u8.ToArray();
		}

		if (rid.StartsWith("osx-", StringComparison.Ordinal)) {
			return MachO(arch switch { "x64" => Intel, "arm64" => AppleSilicon, _ => throw new ArgumentException($"no Mac program for {rid}") });
		}

		return arch switch {
			"x64" => Elf(62), "arm64" => Elf(183), "arm" => Elf(40), "x86" => Elf(3), "riscv64" => Elf(243), "loongarch64" => Elf(258),
			"s390x" => Elf(22, bigEndian: true), "ppc64le" => Elf(21), _ => throw new ArgumentException($"no Linux program for {rid}")
		};
	}

	/// <summary>A 64-bit ELF header: the magic, 64-bit, its byte order, version 1, and the machine at byte 18 in that order.</summary>
	public static byte[] Elf(ushort machine, bool bigEndian = false) {
		byte[] b = new byte[64];
		"\u007FELF"u8.CopyTo(b);
		b[4] = 2;
		b[5] = (byte) (bigEndian ? 2 : 1);
		b[6] = 1;
		if (bigEndian) {
			System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(18), machine);
		} else {
			System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(18), machine);
		}
		return b;
	}

	/// <summary>A 64-bit Mach-O header as it is on disk on both Macs: 0xFEEDFACF little-endian (CF FA ED FE), then the CPU.</summary>
	public static byte[] MachO(uint cpu) {
		byte[] b = new byte[32];
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b, 0xFEEDFACF);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), cpu);
		return b;
	}

	/// <summary>A Mac's universal program, big-endian: the 32-bit list (0xCAFEBABE, 20 bytes each) or the 64-bit one
	/// (0xCAFEBABF, 32 each), with the CPUs it has.</summary>
	public static byte[] Fat(bool wide, params uint[] cpus) {
		int each = wide ? 32 : 20;
		byte[] b = new byte[8 + (each * cpus.Length) + 16];
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(b, wide ? 0xCAFEBABFu : 0xCAFEBABEu);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(4), (uint) cpus.Length);
		for (int i = 0; i < cpus.Length; i++) {
			System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8 + (each * i)), cpus[i]);
		}
		return b;
	}

	/// <summary>
	/// A gamer.farm zip as the release script makes one: flat, the program for <paramref name="rid"/> (this machine unless
	/// named) and gamerFarm.dll - an assembly called gamerFarm at <paramref name="version"/> - and any other files given.
	/// </summary>
	public static byte[] ZipBytes(Version version, string? rid = null, string? exe = null, byte[]? program = null, bool withExe = true,
		IEnumerable<(string Name, string Text)>? extra = null) {
		rid ??= Here;
		using MemoryStream ms = new();

		using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true)) {
			if (withExe) {
				using Stream w = zip.CreateEntry(exe ?? ExeFor(rid)).Open();
				w.Write(program ?? For(rid));
			}

			var made = new System.Reflection.Emit.PersistedAssemblyBuilder(new AssemblyName("gamerFarm") { Version = version }, typeof(object).Assembly);
			made.DefineDynamicModule("gamerFarm");
			using (MemoryStream dll = new()) {
				made.Save(dll);
				using Stream to = zip.CreateEntry("gamerFarm.dll").Open();
				to.Write(dll.ToArray());
			}

			foreach ((string name, string text) in extra ?? []) {
				using StreamWriter w = new(zip.CreateEntry(name).Open());
				w.Write(text);
			}
		}

		return ms.ToArray();
	}

	/// <summary><see cref="ZipBytes"/>, saved at <paramref name="path"/>; the path back.</summary>
	public static string Zip(string path, Version version, string? rid = null, string? exe = null, byte[]? program = null, bool withExe = true,
		IEnumerable<(string Name, string Text)>? extra = null) {
		File.WriteAllBytes(path, ZipBytes(version, rid, exe, program, withExe, extra));
		return path;
	}
}

/// <summary>A pretend Steam for the sale-event and Replay checks: saved pages and answers, notes every nomination and vote. Nothing reaches the network.</summary>
sealed class FakeSaleWeb : GamerFarm.Modules.ISaleWeb, GamerFarm.Modules.IReplayWeb {
	public Dictionary<string, string> Pages { get; } = [];
	public string UserNominations { get; set; } = "";
	public string Recommendations { get; set; } = "";

	/// <summary>2.0.5: Steam's answer per category (null: the read failed), as a real account gets it - each category its own list.</summary>
	public Dictionary<int, string?> RecommendationsByCategory { get; } = [];
	public bool RefuseNominations { get; set; }

	/// <summary>2.0.5: Steam answers a nomination with eresult 1 but keeps the game the category had (the answer lists it, not the new one).</summary>
	public bool KeepOldNomination { get; set; }

	/// <summary>Nominate answers with only the nomination just made (1.8.0), not all of them.</summary>
	public bool OnlyNewInAnswer { get; set; }
	public List<string> Asked { get; } = [];
	public List<(int Category, uint App, int Source)> Nominates { get; } = [];
	public List<(int VoteId, uint App, uint SaleApp)> Votes { get; } = [];
	private readonly Dictionary<int, uint> _nominated = [];
	private readonly Dictionary<int, uint> _voted = [];

	public Task<string?> PageAsync(string path, CancellationToken ct) {
		Asked.Add("PAGE " + path);
		return Task.FromResult(Pages.GetValueOrDefault(path));
	}

	/// <summary>The status a Replay read gets: what's set here, else 404 for a page it doesn't have and 200 for one it does.</summary>
	public Dictionary<string, int> PageStatuses { get; } = [];

	public async Task<(string? Body, int Status)> ReadAsync(string path, CancellationToken ct) {
		string? page = await PageAsync(path, ct).ConfigureAwait(false);

		return (page, PageStatuses.TryGetValue(path, out int status) ? status : page == null ? 404 : 200);
	}

	/// <summary>A community page, from the same saved pages (by path), noted as COMMUNITY.</summary>
	public Task<string?> CommunityAsync(string path, CancellationToken ct) {
		Asked.Add("COMMUNITY " + path);
		return Task.FromResult(Pages.GetValueOrDefault(path));
	}

	/// <summary>What GetUserYearInReview answers (null: Steam wouldn't say).</summary>
	public string? YearInReview { get; set; }

	/// <summary>What GetUserYearInReviewShareImage answers.</summary>
	public string? ReplayShareImage { get; set; }

	/// <summary>Every Web API call with its arguments, for checking what was asked.</summary>
	public List<(string Service, string Method, string Args)> ApiCalls { get; } = [];

	public Task<string?> ApiGetAsync(string service, string method, Dictionary<string, string>? args, CancellationToken ct) {
		Asked.Add($"GET {service}/{method}");
		ApiCalls.Add((service, method, args == null ? "" : string.Join('&', args.Select(static a => a.Key + "=" + a.Value))));

		if (method == "GetUserYearInReview") {
			return Task.FromResult(YearInReview);
		}

		if (method == "GetUserYearInReviewShareImage") {
			return Task.FromResult(ReplayShareImage);
		}

		if (method == "GetUserNominations") {
			foreach ((int c, uint a) in GamerFarm.Modules.SaleEventPages.ParseNominations(UserNominations) ?? []) {
				_nominated[c] = a;
			}

			return Task.FromResult<string?>(UserNominations);
		}

		if (method == "GetNominationRecommendations") {
			using System.Text.Json.JsonDocument r = System.Text.Json.JsonDocument.Parse(args!["input_json"]);
			int rc = r.RootElement.GetProperty("category_id").GetInt32();

			return Task.FromResult(RecommendationsByCategory.TryGetValue(rc, out string? own) ? own : Recommendations);
		}

		if (method == "Nominate") {
			using System.Text.Json.JsonDocument d = System.Text.Json.JsonDocument.Parse(args!["input_json"]);
			int cat = d.RootElement.GetProperty("category_id").GetInt32();
			uint app = d.RootElement.GetProperty("nominated_id").GetUInt32();
			Nominates.Add((cat, app, d.RootElement.GetProperty("source").GetInt32()));

			if (RefuseNominations) {
				return Task.FromResult<string?>("""{"response":{}}""");
			}

			if (KeepOldNomination) {
				_nominated.TryAdd(cat, 1245620);
			} else {
				_nominated[cat] = app;
			}

			if (OnlyNewInAnswer) {
				return Task.FromResult<string?>(System.Text.Json.JsonSerializer.Serialize(new { response = new { nominations = new[] { new { category_id = cat, appid = app, last_updated = 1 } } } }));
			}

			return Task.FromResult<string?>(System.Text.Json.JsonSerializer.Serialize(new { response = new { nominations = _nominated.Select(n => new { category_id = n.Key, appid = n.Value, last_updated = 1 }) } }));
		}

		return Task.FromResult<string?>(null);
	}

	public Task<string?> ApiPostAsync(string service, string method, Dictionary<string, string> form, CancellationToken ct) {
		Asked.Add($"POST {service}/{method}");

		if (method == "SetVote") {
			int id = int.Parse(form["voteid"]);
			uint app = uint.Parse(form["appid"]);
			Votes.Add((id, app, uint.Parse(form["sale_appid"])));
			_voted[id] = app;

			return Task.FromResult<string?>(System.Text.Json.JsonSerializer.Serialize(new { response = new { user_votes = _voted.Select(v => new { voteid = v.Key, appid = v.Value, communityitemid = "1" }) } }));
		}

		return Task.FromResult<string?>(null);
	}
}

/// <summary>A pretend Steam whose page call fails - the Replay claim must say so, not throw out of the module.</summary>
sealed class BrokenReplayWeb : GamerFarm.Modules.IReplayWeb {
	public int Asked { get; private set; }

	public Task<(string? Body, int Status)> ReadAsync(string path, CancellationToken ct) {
		Asked++;

		throw new InvalidOperationException("the connection went");
	}

	public Task<string?> CommunityAsync(string path, CancellationToken ct) {
		Asked++;

		throw new InvalidOperationException("the connection went");
	}

	public Task<string?> ApiGetAsync(string service, string method, Dictionary<string, string>? args, CancellationToken ct) {
		Asked++;

		throw new InvalidOperationException("the connection went");
	}
}

/// <summary>Steam, as far as spending points goes - answers from saved pages, and a list of what would have been bought. Never the network.</summary>
sealed class FakePointsSteam : GamerFarm.Modules.IPointsSteam {
	public long? Balance { get; set; }
	public string? Badges { get; set; }
	public string? Levels { get; set; }
	public SteamKit2.EResult Answer { get; set; } = SteamKit2.EResult.OK;

	/// <summary>Every purchase asked for: the badge and how many levels.</summary>
	public List<(uint DefId, int Levels)> Bought { get; } = [];

	/// <summary>Something that changes once this many balance reads have gone by - Steam moving under a plan.</summary>
	public (int Reads, Action Change)? AfterReads { get; set; }

	private int _reads;

	public Task<long?> BalanceAsync(CancellationToken ct) {
		if ((AfterReads is { } after) && (_reads++ == after.Reads)) {
			after.Change();
		}

		return Task.FromResult(Balance);
	}

	public Task<string?> BadgesAsync(CancellationToken ct) => Task.FromResult(Badges);
	public Task<string?> LevelsAsync(IReadOnlyCollection<uint> appIds, CancellationToken ct) => Task.FromResult(Levels);

	public Task<SteamKit2.EResult> BuyLevelsAsync(uint defId, int levels, CancellationToken ct) {
		Bought.Add((defId, levels));
		return Task.FromResult(Answer);
	}
}

/// <summary>Steam's family calls, faked for the family tests: nothing reaches Steam, and nothing changes on any real family.</summary>
sealed class FakeFamily : GamerFarm.Core.IFamilySteam {
	public ulong Group = 4242;
	public Func<bool>? OnAsk;
	public Dictionary<uint, ulong>? Preferred = [];
	public SteamKit2.EResult SetResult = SteamKit2.EResult.OK;
	public List<(ulong Family, uint App, ulong Lender)> Sets { get; } = [];
	public int Asks;
	public Dictionary<ulong, string> Names { get; } = [];

	public Task<ulong?> FamilyGroupIdAsync(CancellationToken ct) => Task.FromResult<ulong?>(Group);

	public Task<bool> AskRunningAppsAsync(ulong family, CancellationToken ct) {
		Interlocked.Increment(ref Asks);
		return Task.FromResult(OnAsk?.Invoke() ?? true);
	}

	public Task<Dictionary<uint, ulong>?> PreferredLendersAsync(ulong family, CancellationToken ct) => Task.FromResult(Preferred);

	public Task<SteamKit2.EResult> SetPreferredLenderAsync(ulong family, uint app, ulong lender, CancellationToken ct) {
		lock (Sets) {
			Sets.Add((family, app, lender));
		}
		return Task.FromResult(SetResult);
	}

	public string? NameOf(ulong steamId) => Names.GetValueOrDefault(steamId);
}

/// <summary>A pretend Steam for spare items and booster packs: writes down what it was asked to do, does nothing real.</summary>
sealed class FakeSpareSteam : GamerFarm.Core.ISpareSteam {
	public List<ulong> Ground { get; } = [];
	public List<ulong> Sold { get; } = [];
	public List<(ulong Asset, int Sacks)> Packed { get; } = [];
	public List<ulong> Unpacked { get; } = [];
	public List<(string To, ulong Asset)> Sent { get; } = [];
	public List<ulong> Released { get; } = [];
	public HashSet<ulong> Busy { get; init; } = [];
	public HashSet<ulong> FailPackOn { get; init; } = [];
	public bool Refuse { get; init; }
	public int Tries { get; private set; }
	public int SellCalls { get; private set; }
	public int Pauses { get; private set; }

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(40);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) {
		Tries++;

		if (Refuse) {
			return Task.FromResult((false, 0, (string?) "(16)"));
		}

		Ground.Add(item.AssetId);

		return Task.FromResult((true, expected, (string?) null));
	}

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) {
		SellCalls++;
		Sold.AddRange(items.Select(static d => d.Item.AssetId));

		return Task.FromResult((items.Count, $"listed {items.Count}"));
	}

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) {
		Packed.Add((gems.AssetId, sacks));

		return Task.FromResult(FailPackOn.Contains(gems.AssetId) ? (false, (string?) "steam said no") : (true, (string?) null));
	}

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) {
		Unpacked.Add(pack.AssetId);

		return Task.FromResult((true, new List<string> { "Fake Card A", "Fake Card B (foil)", "Fake Card C" }, (string?) null));
	}

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) {
		Sent.AddRange(items.Select(i => (toAccount, i.AssetId)));

		return Task.FromResult($"sent {items.Count}");
	}

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids.Where(id => !Busy.Contains(id))];

	public void Release(IEnumerable<ulong> ids) => Released.AddRange(ids);

	public Task<bool> PauseAsync(CancellationToken ct) {
		Pauses++;

		return Task.FromResult(true);
	}
}

/// <summary>a pretend Steam for spare items that can say the account's day has ended, and be slow.</summary>
sealed class FakeSpareSteamDayEnds : GamerFarm.Core.ISpareSteam {
	public List<ulong> Ground { get; } = [];
	public List<ulong> Unpacked { get; } = [];
	public List<ulong> Packed { get; } = [];
	public int SellCalls { get; private set; }
	public bool Refuse { get; init; }
	public int GrindDelayMs { get; init; }

	/// <summary>Whether the account may still act - the human-mode gate, as the run asks it.</summary>
	public Func<bool> Allowed { get; set; } = static () => true;

	public bool MayAct => Allowed();

	/// <summary>Called as a sale goes to the market, before anything is listed.</summary>
	public Action? OnSell { get; set; }

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(40);

	public async Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) {
		if (GrindDelayMs > 0) {
			await Task.Delay(GrindDelayMs, ct);
		}

		if (Refuse) {
			return (false, 0, "(16)");
		}

		lock (Ground) {
			Ground.Add(item.AssetId);
		}

		return (true, expected, null);
	}

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) {
		OnSell?.Invoke();
		SellCalls++;

		return Task.FromResult((items.Count, $"listed {items.Count}"));
	}

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) {
		Packed.Add(gems.AssetId);

		return Task.FromResult((true, (string?) null));
	}

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) {
		Unpacked.Add(pack.AssetId);

		return Task.FromResult((true, new List<string> { "Fake Card" }, (string?) null));
	}

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult($"sent {items.Count}");

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) {
	}

	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>a pretend Points Shop that can go silent on a purchase (a timeout), and change between reads.</summary>
sealed class FakePointsShopSilent : GamerFarm.Modules.IPointsSteam {
	public long? Balance { get; set; }
	public string? Badges { get; set; }
	public string? Levels { get; set; }
	public Exception? Throw { get; set; }
	public List<(uint DefId, int Levels)> Bought { get; } = [];
	public (int Reads, Action Change)? AfterReads { get; set; }

	private int _reads;

	public Task<long?> BalanceAsync(CancellationToken ct) {
		if ((AfterReads is { } after) && (_reads++ == after.Reads)) {
			after.Change();
		}

		return Task.FromResult(Balance);
	}

	public Task<string?> BadgesAsync(CancellationToken ct) => Task.FromResult(Badges);
	public Task<string?> LevelsAsync(IReadOnlyCollection<uint> appIds, CancellationToken ct) => Task.FromResult(Levels);

	public Task<SteamKit2.EResult> BuyLevelsAsync(uint defId, int levels, CancellationToken ct) {
		if (Throw != null) {
			return Task.FromException<SteamKit2.EResult>(Throw);
		}

		Bought.Add((defId, levels));

		return Task.FromResult(SteamKit2.EResult.OK);
	}
}

/// <summary>the two switches as gamer.farm 1.7.3 reads them from an account's file.</summary>
sealed class Config173Switches {
	public bool SellDuplicates { get; set; }
	public bool UnpackBoosterPacks { get; set; }
}

/// <summary>A pretend Steam for spare items that can be held by scam watch: writes down what it was asked, does nothing real.</summary>
sealed class FakeSpareSteamHeld : GamerFarm.Core.ISpareSteam {
	public bool Held { get; set; }
	public List<ulong> Sold { get; } = [];
	public List<ulong> Sent { get; } = [];

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(0);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) => Task.FromResult((true, expected, (string?) null));

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) {
		Sold.AddRange(items.Select(static d => d.Item.AssetId));

		return Task.FromResult((items.Count, $"listed {items.Count}"));
	}

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((true, (string?) null));

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) {
		Sent.AddRange(items.Select(static i => i.AssetId));

		return Task.FromResult($"sent {items.Count}");
	}

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) { }

	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>a pretend Steam for spare items - lists only some, grinding can throw, scam watch can hold.</summary>
sealed class FakeSpareSteamPartial : GamerFarm.Core.ISpareSteam {
	public int ListOnly { get; init; } = int.MaxValue;
	public bool GrindThrows { get; init; }
	public bool Held { get; init; }

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(40);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) =>
		GrindThrows ? throw new HttpRequestException("connection reset") : Task.FromResult((true, expected, (string?) null));

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) {
		int n = Math.Min(ListOnly, items.Count);

		return Task.FromResult((n, $"fe: listed {n} of {items.Count}"));
	}

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((true, (string?) null));

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) { }

	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>A pretend Steam for spare items whose first gem conversion is followed by 'spare off' (the hold checks).</summary>
sealed class HoldingSteam(Action afterFirst) : GamerFarm.Core.ISpareSteam {
	public List<ulong> Ground { get; } = [];

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(40);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) {
		Ground.Add(item.AssetId);

		if (Ground.Count == 1) {
			afterFirst();
		}

		return Task.FromResult((true, expected, (string?) null));
	}

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) => Task.FromResult((0, ""));

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((false, (string?) "no"));

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((false, new List<string>(), (string?) "no"));

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) {
	}

	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>A pretend Steam for spare items whose sale went up at a price of its own (priced again just before listing).</summary>
sealed class RepricedSpareSteam((string Price, string YouGet) listedAt) : GamerFarm.Core.ISpareSteam {
	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(0);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) => Task.FromResult((true, expected, (string?) null));

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) => Task.FromResult((items.Count, $"listed {items.Count}"));

	public (string Price, string YouGet)? ListedFor(ulong assetId) => listedAt;

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((true, (string?) null));

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) {
	}

	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>A pretend Steam for spare items that writes down, in order, each item turned into gems or listed and each wait between.</summary>
sealed class SpareOrderSteam : GamerFarm.Core.ISpareSteam {
	public List<string> Events { get; } = [];

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(40);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) {
		Events.Add($"gems {item.AssetId}");

		return Task.FromResult((true, expected, (string?) null));
	}

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) {
		Events.AddRange(items.Select(static d => $"sell {d.Item.AssetId}"));

		return Task.FromResult((items.Count, $"listed {items.Count}"));
	}

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((true, (string?) null));

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) {
	}

	public Task<bool> PauseAsync(CancellationToken ct) {
		Events.Add("wait");

		return Task.FromResult(true);
	}
}

/// <summary>
/// The checks' own temp folder: Path.GetTempPath() points into it for the whole run (and for any program a check starts),
/// so what a check leaves behind is found at the end - and goes, instead of piling up in %TEMP% run after run.
/// </summary>
static class TestTemp {
	private static string? _was, _wasTmp, _wasTmpDir;

	public static string Folder { get; private set; } = "";

	public static void Begin() {
		_was = Environment.GetEnvironmentVariable("TEMP");
		_wasTmp = Environment.GetEnvironmentVariable("TMP");
		_wasTmpDir = Environment.GetEnvironmentVariable("TMPDIR");
		Folder = Path.Combine(Path.GetTempPath(), "nf-tests-" + Guid.NewGuid().ToString("N")[..12]);
		Directory.CreateDirectory(Folder);
		Environment.SetEnvironmentVariable("TEMP", Folder);
		Environment.SetEnvironmentVariable("TMP", Folder);
		Environment.SetEnvironmentVariable("TMPDIR", Folder + Path.DirectorySeparatorChar);
	}

	/// <summary>What's still in the folder - a few seconds allowed for what a check let go of in the background - then the folder goes.</summary>
	public static async Task<List<string>> EndAsync() {
		List<string> left = [];

		for (int i = 0; i < 20; i++) {
			left = [.. Directory.EnumerateFileSystemEntries(Folder).Select(static e => Path.GetFileName(e))];

			if (left.Count == 0) {
				break;
			}

			await Task.Delay(250);
		}

		Environment.SetEnvironmentVariable("TEMP", _was);
		Environment.SetEnvironmentVariable("TMP", _wasTmp);
		Environment.SetEnvironmentVariable("TMPDIR", _wasTmpDir);
		Gone(Folder);

		return left;
	}

	/// <summary>A folder deleted with everything in it, tried a few times (a file a check just let go of can still be held a moment).</summary>
	public static void Gone(string folder) {
		for (int i = 0; i < 10; i++) {
			try {
				if (Directory.Exists(folder)) {
					foreach (string f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) {
						File.SetAttributes(f, FileAttributes.Normal);
					}

					Directory.Delete(folder, true);
				}

				return;
			} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				Thread.Sleep(200);
			}
		}
	}
}
/// <summary>
/// Every command in the list, typed every way it's meant to be typed - no account, a wrong account, 'all', and its own
/// sub-commands - against two accounts that are set up but never signed in, so nothing reaches Steam. Each must answer
/// something, and none may fail. Each name it goes by (short and old ones too) must reach it, from the PC and from Steam chat.
/// </summary>
static class CommandSweep {
	/// <summary>Never typed here: they shut the app down, turn the screens off, open a window on this PC, download an update
	/// or sign an account in.</summary>
	private static readonly HashSet<string> NeverTyped = new(StringComparer.OrdinalIgnoreCase) {
		"exit", "screen off", "log folder", "enable robo", "enable person", "restart robo", "restart person", "restart all",
		"update", "update accept", "update now", "update skip", "update versions", "update robo", "update all", "update nosuch",
		"set robo Enabled true", "import asf", "import auto", "start all"
	};

	/// <summary>The sub-commands and arguments each command is documented with, besides no arguments, a wrong account and 'all'.</summary>
	private static readonly Dictionary<string, string[]> Shapes = new(StringComparer.OrdinalIgnoreCase) {
		["status"] = ["robo", "person"],
		["start"] = ["robo"],
		["stop"] = ["robo", "all"],
		["pause"] = ["robo", "robo 30", "robo abc", "all 5"],
		["resume"] = ["robo", "all"],
		["add"] = ["x", "all login", "robo login", "newone login sideways", "bad/name login"],
		["remove"] = [],
		["enable"] = [],
		["disable"] = ["robo"],
		["stuck"] = [],
		["play"] = ["robo", "robo 440", "robo 440,550", "robo none", "robo abc", "nosuch 440"],
		["gamename"] = ["robo", "robo hello there", "robo off", "person gamer.mom"],
		["persona"] = ["robo", "robo online", "robo 3", "robo looking to trade", "robo bogus"],
		["nickname"] = ["robo", "robo New Name"],
		["grind"] = ["robo", "robo 440 2", "robo off", "all 440 1", "all off", "robo abc 2", "robo 440 abc"],
		["human"] = ["person", "person week", "person reroll", "week", "robo"],
		["habits"] = ["person", "person forget", "forget", "robo"],
		["wake"] = ["person", "robo"],
		["hours"] = ["robo", "person"],
		["rotation"] = ["robo", "robo next"],
		["selfcheck"] = ["person", "robo"],
		["cards"] = ["robo"],
		["drops"] = ["robo", "robo 440", "robo next", "robo 440 3", "robo 440 all", "robo off", "robo abc"],
		["match"] = ["do"],
		["sell"] = ["robo", "robo preview", "robo do 3", "robo relist", "robo bogus"],
		["booster"] = ["robo", "robo 440", "open", "open robo", "open robo do", "plan", "plan all", "robo plan"],
		["spare"] = ["preview", "preview robo", "preview all", "on robo", "off robo", "do robo", "bogus"],
		["levelup"] = ["robo", "robo 10", "robo abc"],
		["craft"] = ["now robo", "preview robo", "robo preview", "robo", "preview", "now preview robo"],
		["offers"] = ["robo"],
		["trade"] = ["accept robo 1", "decline robo all", "cancel robo 123", "cancel robo all", "accept", "bogus robo 1"],
		["send"] = ["robo", "robo to person", "robo to", "robo cards", "robo person", "robo to robo"],
		["2fa"] = ["robo"],
		["confirmations"] = ["robo"],
		["confirm"] = ["robo", "robo 1", "robo all"],
		["deny"] = ["robo", "robo 1", "robo all"],
		["achievements"] = ["robo", "robo 440", "robo 440 list", "robo 440 unlock all", "robo 440 lock x", "robo abc"],
		["hunt"] = ["robo", "person"],
		["dlc"] = ["robo", "robo 440", "leave robo 440", "undo robo 440", "leave"],
		["freegames"] = ["robo"],
		["freeitems"] = ["robo"],
		["queue"] = ["robo"],
		["events"] = ["robo"],
		["redeem"] = ["AAAAA-BBBBB-CCCCC", "robo AAAAA-BBBBB-CCCCC", @"C:\nf-nowhere\keys.txt", "robo"],
		["keys"] = ["list", "clear"],
		["value"] = ["robo"],
		["level"] = ["robo"],
		["balance"] = ["robo"],
		["points"] = ["robo", "spend preview", "spend preview robo", "on robo", "off robo", "spend robo", "bogus"],
		["bans"] = ["robo"],
		["scamwatch"] = ["robo", "ok robo", "ok"],
		["health"] = ["robo"],
		["owns"] = ["440", "portal"],
		["privacy"] = ["robo", "robo public", "robo inventory=public comments=friends", "robo bogus=x"],
		["joingroup"] = ["robo", "robo gamerfarm"],
		["addons"] = ["install", "remove", "install nosuch", "bogus"],
		["config"] = ["robo", "robo all"],
		["set"] = ["robo", "robo AcceptFriendRequests", "robo IdleGames 440", "Theme dark", "nosuchkey 1", "robo nosuchkey 1"],
		["backup"] = ["status", "now"],
		["import"] = ["bogus", @"asf C:\nf-nowhere\ASF"],
		["log"] = ["5"],
		["stats"] = ["48"],
		["report"] = ["week"],
		["notify"] = ["test", "link"],
		["plugins"] = [],
		["tutorial"] = ["bogus"],
		["help"] = ["status", "IdleGames", "rot", "zzz", "set IdleGames"],
		["theme"] = ["dark", "light", "pink"],
		["mini"] = ["on", "off"],
		["dashboard"] = ["unlock"],
		["anywhere"] = ["off", "on"],
		["clear"] = [],
		["visitors"] = ["signout"],
		["version"] = [],
		["update"] = ["to", "to abc", "to 1.8.1", "file"],
		["answer"] = ["x"],
		["exit"] = [],
		["fairswap"] = ["robo", "robo 123"],
		["addlicense"] = ["robo", "robo 123", "robo a/440", "all 123", "robo abc"],
		["reload"] = [],
		["screen"] = ["bogus"],
		["swaps"] = ["robo", "preview robo", "check robo", "check", "off robo"],
		["market"] = ["raw", "raw robo", "raw robo history", "raw robo bogus", "raw nosuch history"],
	};

	public static async Task RunAsync(Action<string, bool, string> check) {
		string realRoot = GamerFarm.Config.ConfigStore.Root;
		GamerFarm.Config.GlobalConfig realGlobal = GamerFarm.Config.Live.Global;
		GamerFarm.Core.BotManager? realHost = Commands.Host;
		TimeSpan realWait = Commands.ReplyWithin;
		System.Net.IWebProxy realProxy = HttpClient.DefaultProxy;
		string? logFolder = GamerFarm.Log.Folder;
		string tmpRoot = Path.Combine(Path.GetTempPath(), "nf-every-command-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(tmpRoot, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(tmpRoot);

		// Anything that tries the internet anyway is sent nowhere.
		HttpClient.DefaultProxy = new System.Net.WebProxy("http://127.0.0.1:9");
		Commands.ReplyWithin = TimeSpan.FromSeconds(2);

		try {
			var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false, FileLogging = false });
			var bots = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
				.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;

			// Set up, switched off (so nothing here can sign one in) and never signed in.
			var robot = new GamerFarm.Core.Bot("robo", new GamerFarm.Config.BotConfig { Enabled = false, SteamLogin = "robologin" });
			var person = new GamerFarm.Core.Bot("person", new GamerFarm.Config.BotConfig { Enabled = false, SteamLogin = "personlogin", LegitMode = true, GameWeights = "730:70, 440:30" });
			person.AddModule(new GamerFarm.Modules.HumanMode(person));
			bots["robo"] = robot;
			bots["person"] = person;
			Commands.Host = mgr;

			List<string> broken = [], silent = [], unrouted = [], chatBroken = [];

			async Task<string> Typed(Func<Task<string>> run, string line) {
				Task<string> reply = run();

				if (await Task.WhenAny(reply, Task.Delay(TimeSpan.FromSeconds(30))) != reply) {
					return $"(no answer in 30s to '{line}')";
				}

				return await reply;
			}

			foreach (CommandDef def in Commands.All) {
				string[] names = [.. $"{def.Name}|{def.Aliases}|{def.HiddenAliases}".Split('|', StringSplitOptions.RemoveEmptyEntries)];
				List<string> lines = ["", "nosuch", "all", .. Shapes.GetValueOrDefault(def.Name, [])];

				foreach (string args in lines.Distinct()) {
					string line = (def.Name + " " + args).Trim();

					if (NeverTyped.Contains(line) || NeverTyped.Contains(def.Name)) {
						continue;
					}

					string reply;

					try {
						reply = await Typed(() => Commands.RunAsync(mgr, line), line);
					} catch (Exception e) {
						broken.Add($"{line}: threw {e.GetType().Name}");

						continue;
					}

					if (reply.Contains("' failed: ", StringComparison.Ordinal) || reply.StartsWith("(no answer", StringComparison.Ordinal)) {
						broken.Add($"{line}: {reply}");
					} else if ((reply.Trim().Length == 0) && (def.Name is not "clear")) {
						silent.Add(line);
					}

					// From Steam chat, as the account it was sent to: refused or answered, never a failure.
					try {
						string chat = await Typed(() => Commands.RunAsync(line, "robo"), line);

						if (chat.Contains("' failed: ", StringComparison.Ordinal) || chat.StartsWith("(no answer", StringComparison.Ordinal) || (chat.Trim().Length == 0)) {
							chatBroken.Add($"{line}: {chat}");
						}
					} catch (Exception e) {
						chatBroken.Add($"{line}: threw {e.GetType().Name}");
					}
				}

				// Every name it goes by reaches it - not "That's not a command".
				foreach (string name in names) {
					if (NeverTyped.Contains(def.Name) || (def.Name is "update" or "restart")) {
						continue;
					}

					string reply = await Typed(() => Commands.RunAsync(mgr, name), name);

					if (reply.Contains("not a command", StringComparison.Ordinal)) {
						unrouted.Add(name);
					}
				}
			}

			// What the sweep turned up, each said plainly.
			string Pc(string line) => Commands.RunAsync(mgr, line).GetAwaiter().GetResult();
			string Chat(string line) => Commands.RunAsync(line, "robo").GetAwaiter().GetResult();

			check("habits: an account without human mode says so, not nothing", Pc("habits robo").Contains("human mode is off", StringComparison.Ordinal), Pc("habits robo"));
			check("'all' where the bare command already means every account: human, habits, cards, 2fa, confirmations, selfcheck",
				new[] { "human", "habits", "cards", "2fa", "confirmations", "selfcheck" }.All(c => Pc(c + " all") == Pc(c)), Pc("human all"));
			check("send: to the same account says so, before asking for its Steam ID", Pc("send robo to robo").Contains("same account", StringComparison.Ordinal), Pc("send robo to robo"));
			check("value: an account that isn't logged in isn't 'reading it now'", !Pc("value robo").Contains("reading it now", StringComparison.Ordinal), Pc("value robo"));
			check("addlicense: says 'not logged in' like every other command", Pc("addlicense robo 123").Contains("not logged in", StringComparison.Ordinal), Pc("addlicense robo 123"));

			robot.Resume();
			string mistyped = Chat("stop robbo");
			check("Steam chat: a mistyped account isn't taken as this one ('stop robbo' doesn't stop robo)",
				mistyped.Contains("no account called 'robbo'", StringComparison.Ordinal), mistyped);
			check("Steam chat: '2fa robbo' doesn't give this account's code", Chat("2fa robbo").Contains("no account called 'robbo'", StringComparison.Ordinal), Chat("2fa robbo"));
			check("Steam chat: this account named after a sub-command works ('points off robo')", Chat("points off robo").Contains("is off", StringComparison.Ordinal), Chat("points off robo"));
			check("Steam chat: 'pause 30' still pauses this account", Chat("pause 30").StartsWith("robo: paused for 30m", StringComparison.Ordinal), Chat("pause 30"));
			check("Steam chat: 'human week' is still this account's week", Chat("human week").StartsWith("robo:", StringComparison.Ordinal), Chat("human week"));
			check("Steam chat: 'all' on a command with no account isn't refused (help all, version all, clear all)",
				new[] { "help all", "version all", "clear all" }.All(l => !Chat(l).Contains("only takes commands for itself", StringComparison.Ordinal)), Chat("help all"));
			check("Steam chat: 'config all' is this account's settings, advanced ones too", Chat("config all").StartsWith("robo ", StringComparison.Ordinal), Chat("config all").Split('\n')[0]);
			check("Steam chat: 'status all' and 'stop all' still reach past this account and are refused",
				Chat("status all").Contains("only takes commands for itself", StringComparison.Ordinal) && Chat("stop all").Contains("only takes commands for itself", StringComparison.Ordinal), Chat("stop all"));
			check("Steam chat: selling and making packs are the owner's word, like 'spare do' (looking is fine)",
				Chat("sell robo do").Contains("at the PC", StringComparison.Ordinal) && Chat("sell robo relist").Contains("at the PC", StringComparison.Ordinal)
				&& Chat("booster robo 440").Contains("at the PC", StringComparison.Ordinal) && Chat("booster 440").Contains("at the PC", StringComparison.Ordinal)
				&& !Chat("sell robo preview").Contains("at the PC", StringComparison.Ordinal) && !Chat("booster").Contains("at the PC", StringComparison.Ordinal)
				&& !Chat("booster open").Contains("at the PC", StringComparison.Ordinal), Chat("booster 440"));
			check("swaps check: at the PC it tries the sign-in alone - signed out here, it says so, and swaps stay off",
				(Pc("swaps check robo") == "robo: Steam sign-in for card swaps doesn't work yet - not signed in to Steam") && Pc("swaps robo").Contains("card swaps off", StringComparison.Ordinal)
				&& Pc("swaps check").Contains("one account at a time", StringComparison.Ordinal), Pc("swaps check robo"));
			check("Steam chat: 'swaps check' is the owner's word, like 'swaps on' - it signs the account in through Steam",
				Chat("swaps check").Contains("at the PC", StringComparison.Ordinal) && Chat("swaps check robo").Contains("at the PC", StringComparison.Ordinal)
				&& !Chat("swaps").Contains("at the PC", StringComparison.Ordinal), Chat("swaps check"));

			check("every command: none fails, whatever it's given", broken.Count == 0, string.Join(" | ", broken));
			check("every command: each answers something", silent.Count == 0, string.Join(" | ", silent));
			check("every command: every name and short name reaches its command", unrouted.Count == 0, string.Join(", ", unrouted));
			check("every command: from Steam chat each is answered or refused, never a failure", chatBroken.Count == 0, string.Join(" | ", chatBroken));
		} finally {
			Commands.Host = realHost;
			Commands.ReplyWithin = realWait;
			HttpClient.DefaultProxy = realProxy;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			GamerFarm.Config.Live.Global = realGlobal;
			GamerFarm.Log.Configure(logFolder != null, false, logFolder != null ? Path.GetDirectoryName(logFolder)! : realRoot);

			try {
				Directory.Delete(tmpRoot, true);
			} catch (IOException) {
			}
		}
	}
}

/// <summary>A pretend Steam for gems after a look: writes down, in order, each sack packed, sent or listed and each wait between.</summary>
sealed class SackSteam : GamerFarm.Core.ISpareSteam {
	public List<string> Events { get; } = [];
	public bool MayAct { get; set; } = true;
	public bool Held { get; set; }
	public Action<SackSteam>? AfterPack { get; init; }

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(0);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) => Task.FromResult((true, expected, (string?) null));

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) {
		Events.Add("sell");

		return Task.FromResult((items.Count, $"listed {items.Count}"));
	}

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) {
		Events.Add("pack");
		AfterPack?.Invoke(this);

		return Task.FromResult((true, (string?) null));
	}

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) {
		Events.Add("send");

		return Task.FromResult($"sent {items.Count}");
	}

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) {
	}

	public Task<bool> PauseAsync(CancellationToken ct) {
		Events.Add("wait");

		return Task.FromResult(true);
	}
}

/// <summary>A pretend Steam for spare items whose first gem conversion gets no answer - and whose inventory then says
/// whether it went through anyway.</summary>
sealed class UnclearGrindSteam : GamerFarm.Core.ISpareSteam {
	public bool WentThrough { get; init; }
	public int Checked { get; private set; }
	private int _grinds;

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(80);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) =>
		Task.FromResult(_grinds++ == 0 ? (false, 0, (string?) "no answer") : (true, expected, (string?) null));

	public Task<int?> GemsIfGoneAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) {
		Checked++;

		return Task.FromResult<int?>(WentThrough ? expected : null);
	}

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) => Task.FromResult((0, ""));

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((true, (string?) null));

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) {
	}

	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>A market where every sale is held back (its price couldn't be had) and every item turns into gems.</summary>
sealed class KeepsSalesSteam : GamerFarm.Core.ISpareSteam {
	public List<ulong> Ground { get; } = [];
	public List<ulong> Offered { get; } = [];

	public Task<int?> GemValueAsync(GamerFarm.Core.SpareItem item, CancellationToken ct) => Task.FromResult<int?>(40);

	public Task<(bool Ok, int Gems, string? Why)> GrindAsync(GamerFarm.Core.SpareItem item, int expected, CancellationToken ct) {
		Ground.Add(item.AssetId);

		return Task.FromResult((true, expected, (string?) null));
	}

	public Task<(int Listed, string Said)> SellAsync(IReadOnlyList<GamerFarm.Core.SpareDecision> items, CancellationToken ct) {
		Offered.AddRange(items.Select(static d => d.Item.AssetId));

		return Task.FromResult((0, "listed 0"));
	}

	public Task<(bool Ok, string? Why)> PackSacksAsync(GamerFarm.Core.SpareItem gems, int sacks, CancellationToken ct) => Task.FromResult((true, (string?) null));

	public Task<(bool Ok, List<string> Cards, string? Why)> UnpackAsync(GamerFarm.Core.SpareItem pack, CancellationToken ct) => Task.FromResult((true, new List<string>(), (string?) null));

	public Task<string> SendAsync(IReadOnlyList<GamerFarm.Core.SpareItem> items, string toAccount, CancellationToken ct) => Task.FromResult("");

	public HashSet<ulong> Claim(IEnumerable<ulong> ids) => [.. ids];

	public void Release(IEnumerable<ulong> ids) {
	}

	public Task<bool> PauseAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>A pretend card market for the buying-cards checks: answers from what it's given and notes what it was asked to buy. Nothing reaches Steam.</summary>
sealed class FakeCardMarket : GamerFarm.Modules.ICardMarket {
	/// <summary>1.8.2: what a game's search says its cards cost now, US cents, by game (missing: no answer); how many searches.</summary>
	public Dictionary<uint, Dictionary<string, int>> Searches { get; } = [];
	public int SearchCount { get; private set; }

	public Task<IReadOnlyDictionary<string, int>?> SetSearchAsync(uint app, CancellationToken ct) {
		SearchCount++;

		return Task.FromResult<IReadOnlyDictionary<string, int>?>(Searches.GetValueOrDefault(app));
	}

	public GamerFarm.Modules.CardMarket.Wallet? Wallet { get; set; } = new(1000, 20, false, 0);
	public Dictionary<uint, int> Levels { get; } = [];
	public Dictionary<uint, Dictionary<string, int>> Held { get; } = [];
	public Dictionary<uint, GamerFarm.Modules.CardSet> Sets { get; } = [];
	public List<uint> Cheapest { get; } = [];
	public Dictionary<string, GamerFarm.Modules.CardMarket.Book> Books { get; } = new(StringComparer.Ordinal);
	public List<(string Hash, long Price)> Bought { get; } = [];
	public GamerFarm.Modules.BuyResult Answer { get; set; } = GamerFarm.Modules.BuyResult.Bought;

	/// <summary>After this many price reads, do this - a price or the wallet changing between the plan and the purchase.</summary>
	public (int After, Action Do)? AfterBookReads { get; set; }

	/// <summary>After this many purchases, do this.</summary>
	public (int After, Action Do)? AfterBuys { get; set; }

	private int _reads;

	/// <summary>A card on sale at one price, this many listed.</summary>
	public static GamerFarm.Modules.CardMarket.Book B(long price, int listings = 10) =>
		new(price, 20, listings, price > 0 && listings > 0 ? [(price, listings)] : []);

	public Task<GamerFarm.Modules.CardMarket.Wallet?> WalletAsync(CancellationToken ct) => Task.FromResult(Wallet);
	public Task<IReadOnlyDictionary<uint, int>?> BadgeLevelsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<uint, int>?>(Levels);

	/// <summary>1.8.2: the Steam level and XP the badge read says - null: not known.</summary>
	public (int Level, int Xp)? SteamLevel { get; set; }
	public Task<IReadOnlyDictionary<uint, Dictionary<string, int>>?> CardsAsync(CancellationToken ct) {
		CardsReads++;

		return Task.FromResult<IReadOnlyDictionary<uint, Dictionary<string, int>>?>(CardsFail ? null : Held);
	}

	/// <summary>Reading the inventory fails - Steam refusing a second read a second after the first ("The request is a duplicate").</summary>
	public bool CardsFail { get; set; }

	/// <summary>How many times the inventory was read.</summary>
	public int CardsReads { get; private set; }
	public Task<GamerFarm.Modules.CardSet?> SetAsync(uint app, CancellationToken ct) => Task.FromResult(Sets.GetValueOrDefault(app));
	public Task<IReadOnlyList<uint>?> CheapestGamesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<uint>?>(Cheapest);

	public Task<GamerFarm.Modules.CardMarket.Book?> BookAsync(string hash, CancellationToken ct) {
		_reads++;

		if (AfterBookReads is { } after && (_reads == after.After + 1)) {
			after.Do();
		}

		return Task.FromResult(Books.GetValueOrDefault(hash));
	}

	/// <summary>The order id each purchase hands back the moment it's placed (null: none).</summary>
	public string? OrderId { get; set; }

	/// <summary>Done during a purchase, after the order is placed - to see what's written down by then.</summary>
	public Action? DuringBuy { get; set; }

	/// <summary>Thrown by a purchase, after the order is placed.</summary>
	public Exception? Throws { get; set; }

	/// <summary>What asking about an earlier order says, by its id; the orders asked about.</summary>
	public Dictionary<string, GamerFarm.Modules.BuyAnswer> Checks { get; } = [];
	public List<string> Checked { get; } = [];
	public List<string> CheckedHashes { get; } = [];

	/// <summary>Every price read so far.</summary>
	public int Reads => _reads;

	/// <summary>The tests' clock: this PC's, never a request to Steam.</summary>
	public static Task<DateTime> Clock(CancellationToken ct) => Task.FromResult(DateTime.UtcNow);

	/// <summary>Every order as it was sent - the wallet, its billing details and the tax with it.</summary>
	public List<GamerFarm.Modules.BuyOrder> Orders { get; } = [];

	/// <summary>Sent again with a confirmation (the owner's phone): the answers in turn; run out, still waiting. And what was sent.</summary>
	public Queue<GamerFarm.Modules.BuyAnswer> ResumeAnswers { get; } = new();
	public List<(string Hash, string Confirm)> Resumed { get; } = [];

	/// <summary>priceoverview answers by card (null or missing: no answer).</summary>
	public Dictionary<string, GamerFarm.Core.MarketQuote?> Quotes { get; } = new(StringComparer.Ordinal);

	/// <summary>The confirmation id a Waiting purchase hands back.</summary>
	public string ConfirmId { get; set; } = "c1";

	public Task<GamerFarm.Core.MarketQuote?> QuoteAsync(string hash, int currency, CancellationToken ct) {
		QuoteReads++;

		return Task.FromResult(Quotes.GetValueOrDefault(hash));
	}

	/// <summary>How many priceoverview answers were asked for.</summary>
	public int QuoteReads { get; private set; }

	/// <summary>1.8.2: the inventory the plan read, for listing a dear game's cards (null: none at hand).</summary>
	public GamerFarm.Core.InventoryContents? Inventory { get; set; }

	public Task<GamerFarm.Core.InventoryContents?> InventoryAsync(CancellationToken ct) => Task.FromResult(Inventory);

	public Task<GamerFarm.Modules.BuyAnswer> ResumeAsync(GamerFarm.Modules.BuyOrder order, string confirmation, Action<string>? placed, CancellationToken ct) {
		Resumed.Add((order.Hash, confirmation));
		var answer = ResumeAnswers.Count > 0 ? ResumeAnswers.Dequeue() : new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Waiting, order.Price + order.Tax, "", null, confirmation);

		if (answer.Order != null) {
			placed?.Invoke(answer.Order);
		}

		return Task.FromResult(answer);
	}

	public Task<GamerFarm.Modules.BuyAnswer> BuyAsync(GamerFarm.Modules.BuyOrder order, Action<string>? placed, CancellationToken ct) {
		string hash = order.Hash;
		long price = order.Price;
		Orders.Add(order);
		Bought.Add((hash, price));

		if (OrderId != null) {
			placed?.Invoke(OrderId);
		}

		DuringBuy?.Invoke();

		if (AfterBuys is { } after && (Bought.Count == after.After)) {
			after.Do();
		}

		if (Throws != null) {
			throw Throws;
		}

		return Task.FromResult(new GamerFarm.Modules.BuyAnswer(Answer, Answer is GamerFarm.Modules.BuyResult.Bought or GamerFarm.Modules.BuyResult.Waiting ? price + order.Tax : 0, "", OrderId,
			Answer == GamerFarm.Modules.BuyResult.Waiting ? ConfirmId : null));
	}

	public Task<GamerFarm.Modules.BuyAnswer> CheckOrderAsync(string orderId, long price, string hash, CancellationToken ct) {
		Checked.Add(orderId);
		CheckedHashes.Add(hash);

		return Task.FromResult(Checks.GetValueOrDefault(orderId) ?? new GamerFarm.Modules.BuyAnswer(GamerFarm.Modules.BuyResult.Unsure, price, "", orderId));
	}
}

/// <summary>A pretend card swapping: every card can come by a swap for this much.</summary>
sealed class FakeCardSwaps : GamerFarm.Modules.ICardSwaps {
	public long Cost { get; set; }
	public Task<long?> SwapCostAsync(GamerFarm.Core.Bot? bot, uint app, string hash, CancellationToken ct) => Task.FromResult<long?>(Cost);
}

/// <summary>A pretend gamer.mom for card swaps: answers every request with <see cref="Reply"/> and notes what it was sent. Nothing reaches the network.</summary>
sealed class FakeSwapSite : HttpMessageHandler {
	public List<string> Bodies { get; } = [];
	public List<string> Urls { get; } = [];
	public string Reply { get; set; } = "{\"m\":[],\"up\":true,\"wait\":0}";

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
		Bodies.Add(request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct));
		Urls.Add(request.RequestUri?.ToString() ?? "");

		return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(Reply) };
	}
}

/// <summary>The 1.8.2 card swap checks, in a method of their own (see "1.8.2: card swaps" above). Fakes only - nothing reaches Steam or gamer.mom.</summary>
static class CardSwapChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		// What these checks write - the accounts' card swap files, the market prices they make up - goes again at the end, so
		// every run starts from the same place.
		string stateDir = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state");
		string pricesFile = Path.Combine(stateDir, "spareprices.json");
		string? pricesBefore = File.Exists(pricesFile) ? File.ReadAllText(pricesFile) : null;
		void Tidy() {
			foreach (string f in Directory.Exists(stateDir) ? Directory.GetFiles(stateDir, "cardswaps*.json") : []) {
				File.Delete(f);
			}

			GamerFarm.Core.CardExchange.Ledger.Reset();
		}
		Tidy();

		const BindingFlags SwInst = BindingFlags.NonPublic | BindingFlags.Instance;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Core.SwapRules.Card SC(ulong cls, uint game = 440) => new(game, cls);
		Dictionary<GamerFarm.Core.SwapRules.Card, int> Held(params (ulong Cls, int N)[] piles) => piles.ToDictionary(p => SC(p.Cls), p => p.N);

		// ── ArchiSteamFarm's rules, as it has them ──
		Check("swap rules: 1 1 → 0 2 loses a card - not neutral (ASF)", !GamerFarm.Core.SwapRules.NeutralOrBetter(Held((1, 1), (2, 1)), [SC(1)], [SC(2)]));
		Check("swap rules: 0 2 → 1 1 gains a card - better (ASF)", GamerFarm.Core.SwapRules.NeutralOrBetter(Held((2, 2)), [SC(2)], [SC(1)]));
		Check("swap rules: 2 2 2 → 3 2 1 loses a set - not neutral (ASF)", !GamerFarm.Core.SwapRules.NeutralOrBetter(Held((1, 2), (2, 2), (3, 2)), [SC(3)], [SC(1)]));
		Check("swap rules: 3 2 1 → 2 2 2 gains a set - better (ASF)", GamerFarm.Core.SwapRules.NeutralOrBetter(Held((1, 3), (2, 2), (3, 1)), [SC(1)], [SC(3)]));
		Check("swap rules: 3 1 → 2 2 better; 2 2 → 3 1 not", GamerFarm.Core.SwapRules.NeutralOrBetter(Held((1, 3), (2, 1)), [SC(1)], [SC(2)])
			&& !GamerFarm.Core.SwapRules.NeutralOrBetter(Held((1, 2), (2, 2)), [SC(1)], [SC(2)]));
		Check("swap rules: a card it doesn't have can't be given", !GamerFarm.Core.SwapRules.NeutralOrBetter(Held((1, 3)), [SC(2)], [SC(1)]));
		Check("swap rules: a game it only gets cards in can't lose anything", GamerFarm.Core.SwapRules.NeutralOrBetter(Held((1, 3), (2, 1)), [SC(1)], [SC(2), SC(7, 570)]));
		Check("swap rules: one for one in every game - not 2 for 1, not one game for another",
			GamerFarm.Core.SwapRules.OneForOne([SC(1), SC(5, 570)], [SC(2), SC(6, 570)]) && !GamerFarm.Core.SwapRules.OneForOne([SC(1), SC(1)], [SC(2)])
			&& !GamerFarm.Core.SwapRules.OneForOne([SC(1)], [SC(6, 570)]) && !GamerFarm.Core.SwapRules.OneForOne([], []));
		Check("swap rules: price - 0 means never worth less; 1 cent lets 12 go for 11, not for 10",
			!GamerFarm.Core.SwapRules.PriceOk(12, 11, 0) && GamerFarm.Core.SwapRules.PriceOk(12, 12, 0) && GamerFarm.Core.SwapRules.PriceOk(12, 11, 1)
			&& !GamerFarm.Core.SwapRules.PriceOk(12, 10, 1) && !GamerFarm.Core.SwapRules.PriceOk(12, 11, -5));

		// ── what the list says, and never says ──
		GamerFarm.Core.CardExchange.OwnCard Own(ulong asset, ulong cls, bool tradable = true, uint game = 440, string? name = null) =>
			new(asset, cls, game, $"{game}-{name ?? "Card" + cls}", name ?? "Card" + cls, tradable, 1);
		var rules1 = new GamerFarm.Core.CardExchange.Rules(1, [], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
		var none = new HashSet<ulong>();
		List<GamerFarm.Core.CardExchange.OwnCard> mine = [Own(1, 10), Own(2, 10), Own(3, 10), Own(4, 20), Own(5, 30, tradable: false), Own(6, 30), Own(7, 30)];
		var give = GamerFarm.Core.CardExchange.Giveable(mine, none, rules1);
		Check("swap list: 3 copies, keep 1 → 2 may go; 1 copy → none (never the last copy)",
			(give.GetValueOrDefault(SC(10))?.Count == 2) && !give.ContainsKey(SC(20)), string.Join(" ", give.Select(g => $"{g.Key.ClassId}:{g.Value.Count}")));
		Check("swap list: a copy that can't be traded counts as held but never goes (3 held, 1 locked → 2 may go)", give.GetValueOrDefault(SC(30)) is { Count: 2 } g30 && !g30.Contains(5));
		var keep2 = GamerFarm.Core.CardExchange.Giveable(mine, none, rules1 with { Keep = 2 });
		Check("swap list: \"Keep this many of each card\" 2 → 1 of 3 may go", keep2.GetValueOrDefault(SC(10))?.Count == 1);
		Check("swap list: \"never touch\" games and names are never offered",
			!GamerFarm.Core.CardExchange.Giveable(mine, none, rules1 with { KeepGames = [440] }).Any()
			&& !GamerFarm.Core.CardExchange.Giveable(mine, none, rules1 with { KeepNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "card10", "440-Card30" } }).Keys.Any(k => k.ClassId is 10 or 30));
		var busyOne = new HashSet<ulong> { 1 };
		Check("swap list: a copy on an offer (or promised to a match) is neither held nor given", GamerFarm.Core.CardExchange.Giveable(mine, busyOne, rules1).GetValueOrDefault(SC(10)) is { Count: 1 } b10 && !b10.Contains(1));
		var rows = GamerFarm.Core.CardExchange.BuildList(mine, none, rules1, h => h == "440-Card10" ? 7 : null, _ => 9, _ => 2);
		Check("swap list: a game goes with every card of it held (the one-copy card too), its set size and badge level; no price is 0",
			rows.Count == 1 && rows[0] is { Game: 440, SetSize: 9, Level: 2 } && rows[0].Cards.Count == 3
			&& rows[0].Cards.Single(c => c.ClassId == 20) is { Held: 1, Give.Count: 0, Usd: 0 } && rows[0].Cards.Single(c => c.ClassId == 10) is { Held: 3, Usd: 7, Hash: "440-Card10" });
		Check("swap list: a game with nothing to give isn't listed", GamerFarm.Core.CardExchange.BuildList([Own(1, 10), Own(2, 20)], none, rules1, _ => 5, _ => 0, _ => 0).Count == 0);
		List<GamerFarm.Core.CardExchange.OwnCard> big = [.. Enumerable.Range(1, 41).SelectMany(i => new[] { Own((ulong) (i * 10), (ulong) i), Own((ulong) (i * 10 + 1), (ulong) i) })];
		Check("swap list: a game with more cards than gamer.mom takes (40) is left off", GamerFarm.Core.CardExchange.BuildList(big, none, rules1, _ => 5, _ => 0, _ => 0).Count == 0);
		var acct = GamerFarm.Core.CardExchange.AccountJson(76561198000000001, "AbCd1234", 1, true, -1, false, ["a1b2c3d4e5f6"], rows);
		Check("swap list: an account goes as gamer.mom reads it - steamid and ids as text, cards as [class, held, cents, name, ids]",
			acct.ToJsonString() == "{\"s\":\"76561198000000001\",\"t\":\"AbCd1234\",\"l\":1,\"nh\":1,\"eh\":-1,\"c\":0,\"o\":[\"a1b2c3d4e5f6\"],\"g\":[[440,9,2,[[\"10\",3,7,\"440-Card10\",[\"1\",\"2\"]],[\"20\",1,0,\"440-Card20\",[]],[\"30\",3,0,\"440-Card30\",[\"6\",\"7\"]]]]]}",
			acct.ToJsonString());
		Check("swap list: most a swap may lose in US cents - dollars as they are, another currency at its rate (rounded down), 0 without a rate",
			GamerFarm.Core.CardExchange.UsdLoss(5, 1, null) == 5 && GamerFarm.Core.CardExchange.UsdLoss(5, 3, 0.9) == 5 && GamerFarm.Core.CardExchange.UsdLoss(100, 5, 80) == 1
			&& GamerFarm.Core.CardExchange.UsdLoss(5, 3, null) == 0 && GamerFarm.Core.CardExchange.UsdLoss(0, 1, null) == 0);

		// ── reading the inventory: normal cards only ──
		var inv = new GamerFarm.Core.InventoryContents { Complete = true };
		void Put(ulong asset, string cls, string inst, string type, string name, string cardClass, string border, int tradable, string game = "440") {
			inv.Assets.Add(System.Text.Json.JsonDocument.Parse($"{{\"assetid\":\"{asset}\",\"classid\":\"{cls}\",\"instanceid\":\"{inst}\",\"amount\":\"1\"}}").RootElement);
			inv.Descriptions[cls + "_" + inst] = System.Text.Json.JsonDocument.Parse($"{{\"classid\":\"{cls}\",\"instanceid\":\"{inst}\",\"type\":\"{type}\",\"name\":\"{name}\",\"market_hash_name\":\"{game}-{name}\",\"market_fee_app\":\"{game}\",\"tradable\":{tradable},\"tags\":[{{\"category\":\"item_class\",\"internal_name\":\"{cardClass}\"}},{{\"category\":\"cardborder\",\"internal_name\":\"{border}\"}}]}}").RootElement;
		}
		Put(101, "10", "0", "Team Fortress 2 Trading Card", "Scout", "item_class_2", "cardborder_0", 1);
		Put(102, "10", "0", "Team Fortress 2 Trading Card", "Scout", "item_class_2", "cardborder_0", 1);
		Put(103, "10", "1", "Team Fortress 2 Trading Card", "Scout", "item_class_2", "cardborder_0", 0);
		Put(104, "20", "0", "Team Fortress 2 Trading Card", "Heavy", "item_class_2", "cardborder_0", 1);
		Put(105, "11", "0", "Team Fortress 2 Foil Trading Card", "Scout (Foil)", "item_class_2", "cardborder_1", 1);
		Put(106, "12", "0", "Team Fortress 2 Profile Background", "Mann Co.", "item_class_3", "", 1);
		Put(107, "13", "0", "Team Fortress 2 Emoticon", ":tf2:", "item_class_4", "", 1);
		var read = GamerFarm.Core.CardExchange.ReadCards(inv);
		Check("swap list: only normal trading cards are read - no foils, backgrounds or emoticons; a locked copy is read as locked",
			read.Count == 4 && read.All(c => c.ClassId is 10 or 20) && read.Single(c => c.AssetId == 103) is { Tradable: false } && read[0].Hash == "440-Scout",
			string.Join(" ", read.Select(c => $"{c.AssetId}:{c.ClassId}:{c.Tradable}")));

		// ── the note on the offer, and gamer.mom's answer ──
		Check("swap note: only \"nocat.farm card swap #\" with a 12-hex match id names a match",
			GamerFarm.Core.CardExchange.MatchIdOf("nocat.farm card swap #a1b2c3d4e5f6") == "a1b2c3d4e5f6" && GamerFarm.Core.CardExchange.MatchIdOf("nocat.farm card swap #A1B2C3D4E5F6") == null
			&& GamerFarm.Core.CardExchange.MatchIdOf("nocat.farm card swap #a1b2") == null && GamerFarm.Core.CardExchange.MatchIdOf("hi") == null && GamerFarm.Core.CardExchange.MatchIdOf("") == null);
		// 2.0.1: the note sent says gamer.farm; the one from before is still read.
		Check("swap note (2.0.1): sent as \"gamer.farm card swap #\", the old note still read",
			GamerFarm.Core.CardExchange.Tag == "gamer.farm card swap #" && GamerFarm.Core.CardExchange.MatchIdOf("nocat.farm card swap #a1b2c3d4e5f6") == "a1b2c3d4e5f6");
		Check("swap note (2.0.0): \"gamer.farm card swap #\" names a match as well, by the same rules",
			GamerFarm.Core.CardExchange.MatchIdOf("gamer.farm card swap #a1b2c3d4e5f6") == "a1b2c3d4e5f6" && GamerFarm.Core.CardExchange.MatchIdOf("gamer.farm card swap #a1b2") == null
			&& GamerFarm.Core.CardExchange.MatchIdOf("gamer.farm card swap #A1B2C3D4E5F6") == null && GamerFarm.Core.CardExchange.MatchIdOf("other.farm card swap #a1b2c3d4e5f6") == null);
		const ulong MeId = 76561198000000101UL, YouId = 76561198000000202UL;
		string replyJson = "{\"m\":[{\"id\":\"a1b2c3d4e5f6\",\"t\":1760000000000,\"me\":\"76561198000000101\",\"you\":\"76561198000000202\",\"send\":true,\"tok\":\"Tok12345\",\"p\":[[440,\"10\",\"440-Scout\",\"101\",5,\"30\",\"440-Pyro\",\"901\",6]]},"
			+ "{\"id\":\"bbbbbbbbbbbb\",\"t\":1760000000000,\"me\":\"76561198000000101\",\"you\":\"76561198000000202\",\"send\":true,\"p\":[[440,\"10\",\"440-Scout\",\"101\",5,\"30\",\"440-Pyro\",\"901\",6]]},"
			+ "{\"id\":\"cccccccccccc\",\"t\":1760000000000,\"me\":\"76561198000000101\",\"you\":\"76561198000000202\",\"send\":false,\"p\":[[440,\"10\",\"440-Scout\",\"x\",5,\"30\",\"440-Pyro\",\"901\",6]]}],\"up\":true,\"wait\":10800}";
		var reply = GamerFarm.Core.CardExchange.ParseReply(replyJson);
		Check("swap answer: a match is read whole; one to send without the partner's token, or with a part it can't read, is skipped - never guessed",
			reply is { Up: true, Wait: 10800, Matches.Count: 1 } && reply.Matches[0] is { Id: "a1b2c3d4e5f6", Me: MeId, You: YouId, Send: true, Token: "Tok12345" }
			&& reply.Matches[0].Pairs.Single() == new GamerFarm.Core.CardExchange.Pair(440, 10, "440-Scout", 101, 5, 30, "440-Pyro", 901, 6));
		Check("swap answer: not JSON, or no matches in it, is no answer", GamerFarm.Core.CardExchange.ParseReply("<html>") == null && GamerFarm.Core.CardExchange.ParseReply("{\"x\":1}") == null);

		// ── the receiving side's check ──
		GamerFarm.Core.TradeOffers.Item Ci(ulong asset, ulong cls, string name, string type = "Team Fortress 2 Trading Card", uint app = 753, uint game = 440) =>
			new(app, "6", asset, cls, 0, 1, type, name, game, true, "", $"{game}-{name}");
		var recvMatch = new GamerFarm.Core.CardExchange.Match("a1b2c3d4e5f6", DateTime.UtcNow, MeId, YouId, false, "", [
			new(440, 10, "440-Scout", 101, 5, 30, "440-Pyro", 901, 6), new(440, 10, "440-Scout", 102, 5, 40, "440-Spy", 902, 5)]);
		GamerFarm.Core.TradeOffers.Offer Offer(List<GamerFarm.Core.TradeOffers.Item> giving, List<GamerFarm.Core.TradeOffers.Item> receiving, ulong from = YouId) =>
			new(555, from, GamerFarm.Core.TradeOffers.Active, false, null, giving, receiving, 0, "gamer.farm card swap #a1b2c3d4e5f6");
		var recvHeld = Held((10, 4), (30, 0), (40, 1));
		var prices = new Dictionary<string, int> { ["440-Scout"] = 5, ["440-Pyro"] = 6, ["440-Spy"] = 5 };
		(GamerFarm.Core.CardExchange.Verdict V, GamerFarm.Core.Said Why, long Give, long Get) Verify(GamerFarm.Core.TradeOffers.Offer o, GamerFarm.Core.CardExchange.Match? m = null,
			Dictionary<GamerFarm.Core.SwapRules.Card, int>? h = null, long loss = 1, Dictionary<string, int>? p = null) =>
			GamerFarm.Core.CardExchange.Verify(o, m ?? recvMatch, h ?? recvHeld, i => (p ?? prices).TryGetValue(i.Hash, out int c) ? c : null, loss);
		var whole = Verify(Offer([Ci(101, 10, "Scout"), Ci(102, 10, "Scout")], [Ci(901, 30, "Pyro"), Ci(902, 40, "Spy")]));
		Check("swap check: exactly what was paired, good for the sets, worth it → accepted, both prices known", whole.V == GamerFarm.Core.CardExchange.Verdict.Accept && whole is { Give: 10, Get: 11 }, $"{whole.V} {whole.Why.ToEnglish()}");
		Check("swap check: some of the pairs (one of two) → accepted too",
			Verify(Offer([Ci(101, 10, "Scout")], [Ci(901, 30, "Pyro")])).V == GamerFarm.Core.CardExchange.Verdict.Accept);
		Check("swap check: another copy of the same card than the one paired is the same swap", Verify(Offer([Ci(103, 10, "Scout")], [Ci(901, 30, "Pyro")])).V == GamerFarm.Core.CardExchange.Verdict.Accept);
		Check("swap check: asks for one more card than paired → bad", Verify(Offer([Ci(101, 10, "Scout"), Ci(102, 10, "Scout"), Ci(103, 10, "Scout")], [Ci(901, 30, "Pyro"), Ci(902, 40, "Spy"), Ci(903, 40, "Spy")])).V == GamerFarm.Core.CardExchange.Verdict.Bad);
		Check("swap check: a different card asked for, or a different one given → bad",
			Verify(Offer([Ci(104, 20, "Heavy")], [Ci(901, 30, "Pyro")])).V == GamerFarm.Core.CardExchange.Verdict.Bad
			&& Verify(Offer([Ci(101, 10, "Scout")], [Ci(904, 50, "Medic")])).V == GamerFarm.Core.CardExchange.Verdict.Bad);
		Check("swap check: anything that isn't a normal card in it (a foil, a CS2 skin, gems) → bad",
			Verify(Offer([Ci(101, 10, "Scout")], [Ci(901, 30, "Pyro", "Team Fortress 2 Foil Trading Card")])).V == GamerFarm.Core.CardExchange.Verdict.Bad
			&& Verify(Offer([Ci(101, 10, "Scout"), Ci(77, 77, "AK-47", "Rifle", 730, 730)], [Ci(901, 30, "Pyro"), Ci(902, 40, "Spy")])).V == GamerFarm.Core.CardExchange.Verdict.Bad
			&& Verify(Offer([Ci(101, 10, "Scout")], [])).V == GamerFarm.Core.CardExchange.Verdict.Bad);
		Check("swap check: two cards out for one in → bad (not one for one)", Verify(Offer([Ci(101, 10, "Scout"), Ci(102, 10, "Scout")], [Ci(901, 30, "Pyro")])).V == GamerFarm.Core.CardExchange.Verdict.Bad);
		Check("swap check: from another account than the one paired, an unknown match, or one this side sends → nobody blamed, left",
			Verify(Offer([Ci(101, 10, "Scout")], [Ci(901, 30, "Pyro")], from: 76561198000000999UL)).V == GamerFarm.Core.CardExchange.Verdict.Unknown
			&& GamerFarm.Core.CardExchange.Verify(Offer([Ci(101, 10, "Scout")], [Ci(901, 30, "Pyro")]), null, recvHeld, _ => 5, 1).Verdict == GamerFarm.Core.CardExchange.Verdict.Unknown
			&& Verify(Offer([Ci(101, 10, "Scout")], [Ci(901, 30, "Pyro")]), recvMatch with { Send = true }).V == GamerFarm.Core.CardExchange.Verdict.Unknown);
		Check("swap check: its cards changed since and it would set a set back now → declined, not bad",
			Verify(Offer([Ci(101, 10, "Scout")], [Ci(901, 30, "Pyro")]), h: Held((10, 1), (30, 1))).V == GamerFarm.Core.CardExchange.Verdict.Decline);
		Check("swap check: no fresh price for a card in it → waits, never accepted on a guess",
			Verify(Offer([Ci(101, 10, "Scout")], [Ci(901, 30, "Pyro")]), p: new() { ["440-Scout"] = 5 }).V == GamerFarm.Core.CardExchange.Verdict.Wait);
		var cheap = Verify(Offer([Ci(101, 10, "Scout")], [Ci(902, 40, "Spy")]), p: new() { ["440-Scout"] = 7, ["440-Spy"] = 5 });
		Check("swap check: worth 2 cents less with a 1-cent limit → declined, both prices said", cheap.V == GamerFarm.Core.CardExchange.Verdict.Decline && cheap is { Give: 7, Get: 5 });
		Check("swap check: the same with a 2-cent limit → accepted; 0 → never worth less",
			Verify(Offer([Ci(101, 10, "Scout")], [Ci(902, 40, "Spy")]), loss: 2, p: new() { ["440-Scout"] = 7, ["440-Spy"] = 5 }).V == GamerFarm.Core.CardExchange.Verdict.Accept
			&& Verify(Offer([Ci(101, 10, "Scout")], [Ci(902, 40, "Spy")]), loss: 0, p: new() { ["440-Scout"] = 6, ["440-Spy"] = 5 }).V == GamerFarm.Core.CardExchange.Verdict.Decline);
		var undescribed = Offer([Ci(101, 10, "Scout") with { Described = false }], [Ci(901, 30, "Pyro")]);
		Check("swap check: Steam didn't say what an item is → waits", Verify(undescribed).V == GamerFarm.Core.CardExchange.Verdict.Wait);

		// ── the sending side's own check ──
		var sendMatch = new GamerFarm.Core.CardExchange.Match("dddddddddddd", DateTime.UtcNow, MeId, YouId, true, "Tok12345", [
			new(440, 10, "440-Card10", 1, 5, 40, "440-Card40", 901, 6), new(440, 30, "440-Card30", 6, 5, 50, "440-Card50", 902, 5)]);
		var sp = new Dictionary<string, int> { ["440-Card10"] = 5, ["440-Card30"] = 5, ["440-Card40"] = 6, ["440-Card50"] = 5 };
		List<GamerFarm.Core.CardExchange.Chosen> Choose(Dictionary<string, int> p, long loss, out GamerFarm.Core.Said why, out List<string> unpriced, IReadOnlyList<GamerFarm.Core.CardExchange.OwnCard>? cards = null, HashSet<ulong>? busy = null) =>
			GamerFarm.Core.CardExchange.Choose(sendMatch, cards ?? mine, busy ?? none, rules1, h => p.TryGetValue(h, out int c) ? c : null, loss, out why, out unpriced);
		var all = Choose(sp, 1, out _, out _);
		Check("swap send: both pairs go, with the copies gamer.mom paired and both prices", all.Count == 2 && all[0] is { Asset: 1, GivePrice: 5, GetPrice: 6 } && all[1].Asset == 6);
		var gone = Choose(sp, 1, out GamerFarm.Core.Said goneWhy, out _, busy: [1, 2, 3]);
		Check("swap send: a card of ours that's gone (or now on an offer) - its pair is left out", gone.Count == 1 && gone[0].Pair.Give == 30 && goneWhy.English.Contains("changed", StringComparison.Ordinal));
		var swapOther = Choose(sp, 1, out _, out _, busy: [1]);
		Check("swap send: the copy paired is gone but another may go → that one goes", swapOther.Count == 2 && swapOther[0].Asset == 2);
		var costly = Choose(new() { ["440-Card10"] = 9, ["440-Card30"] = 5, ["440-Card40"] = 6, ["440-Card50"] = 5 }, 1, out GamerFarm.Core.Said costlyWhy, out _);
		Check("swap send: over the limit → the pair that costs most comes out until it isn't", costly.Count == 1 && costly[0].Pair.Give == 30 && costlyWhy.English.Contains("limit", StringComparison.Ordinal));
		var unpricedOut = Choose(new() { ["440-Card10"] = 5, ["440-Card40"] = 6 }, 1, out _, out List<string> unpricedList);
		Check("swap send: a pair with a card that has no fresh price is left out, and the card listed to be priced",
			unpricedOut.Count == 1 && unpricedOut[0].Pair.Give == 10 && unpricedList.SequenceEqual(["440-Card30", "440-Card50"]), string.Join(",", unpricedList));
		var setBack = Choose(sp, 1, out _, out _, cards: [Own(1, 10), Own(2, 10), Own(3, 40), Own(4, 40), Own(6, 30), Own(7, 30)]);
		Check("swap send: its cards changed and a pair would set a set back now → it comes out", setBack.All(c => c.Pair.Give != 10), string.Join(",", setBack.Select(c => c.Pair.Give)));

		// ── the account's ledger, the switch, what's open and promised ──
		GamerFarm.Core.CardExchange.Ledger.Reset();
		var swBot = new GamerFarm.Core.Bot("harness-swaps", new GamerFarm.Config.BotConfig());
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(swBot, MeId);
		typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(swBot, SteamKit2.ECurrencyCode.USD);
		Check("swaps switch: off by default, and on in the settings alone isn't on", !swBot.Cfg.CardSwaps && (swBot.Cfg.CardSwapMaxLoss == 0.03f) && swBot.Cfg.CardSwapSkipHeld && (swBot.Cfg.CardSwapsPerDay == 5)
			&& !GamerFarm.Core.CardExchange.On(swBot.Cfg, swBot.Name));
		swBot.Cfg.CardSwaps = true;
		Check("swaps switch: switched on in the settings without its preview → put back off", GamerFarm.Core.Switches.Settle(swBot.Cfg, swBot.Name) && !swBot.Cfg.CardSwaps);
		GamerFarm.Core.Switches.Set(swBot, GamerFarm.Core.Switches.Swaps, true);
		Check("swaps switch: turned on through its preview → the switch and its go-ahead together; the word 'swaps' names it",
			GamerFarm.Core.CardExchange.On(swBot.Cfg, swBot.Name) && (GamerFarm.Core.Switches.FeatureOfWord("swaps") == "CardSwaps") && (GamerFarm.Core.Switches.FeatureOf("CardSwaps") == "CardSwaps"));
		var swLedger = GamerFarm.Core.CardExchange.Ledger.Load(swBot.Name);
		DateTime swNow = DateTime.UtcNow;
		GamerFarm.Core.CardExchange.Remember([sendMatch, recvMatch with { Id = "eeeeeeeeeeee" }, sendMatch with { Id = "ffffffffffff", Made = swNow.AddDays(-3) }]);
		Check("swaps open: matches not acted on yet are open (an old one isn't); this account's copies in them are promised",
			GamerFarm.Core.CardExchange.OpenIds(swBot.Name, MeId, swNow).OrderBy(x => x).SequenceEqual(["dddddddddddd", "eeeeeeeeeeee"])
			&& GamerFarm.Core.CardExchange.Reserved(swBot.Name, MeId, swNow).SetEquals([1UL, 6UL, 101UL, 102UL]));
		swLedger.SetState("dddddddddddd", "sent", YouId, swNow, 4242);
		swLedger.SetState("eeeeeeeeeeee", "done", YouId, swNow);
		Check("swaps open: an offer out stays open; one done isn't", GamerFarm.Core.CardExchange.OpenIds(swBot.Name, MeId, swNow).SequenceEqual(["dddddddddddd"]));
		swLedger.Counted(swNow, TimeSpan.FromMinutes(50));
		swLedger.Counted(swNow, TimeSpan.Zero);
		Check("swaps count: two today; a new local day starts at 0", (swLedger.DoneToday(swNow) == 2) && (swLedger.DoneToday(swNow.AddDays(1)) == 0));
		GamerFarm.Core.CardExchange.Ledger.Reset();
		Check("swaps ledger: kept on disk - the go-ahead, today's count, what happened", GamerFarm.Core.CardExchange.Ledger.Load(swBot.Name) is { Approved: true } back
			&& (back.DoneToday(swNow) == 2) && (back.Of("dddddddddddd") is { State: "sent", Offer: 4242 }));
		Check("swaps ledger: a removed account's file goes with it", GamerFarm.Config.ConfigStore.AccountFiles.Contains(("state", "cardswaps-", ".json")));
		GamerFarm.Core.Switches.Set(swBot, GamerFarm.Core.Switches.Swaps, false);
		Check("swaps switch: off clears its go-ahead too", !swBot.Cfg.CardSwaps && !GamerFarm.Core.CardExchange.Ledger.Load(swBot.Name).Approved);
		await swBot.DisposeAsync();

		// ── the sending side, with a pretend Steam ──
		GamerFarm.Core.CardExchange.Ledger.Reset();
		var sBot = new GamerFarm.Core.Bot("harness-swapsend", new GamerFarm.Config.BotConfig());
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(sBot, MeId);
		typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(sBot, SteamKit2.ECurrencyCode.USD);
		GamerFarm.Core.Switches.Set(sBot, GamerFarm.Core.Switches.Swaps, true);
		var sender = new GamerFarm.Modules.CardSwaps(sBot);
		Type cst = typeof(GamerFarm.Modules.CardSwaps);
		void Seam(string name, object value) => cst.GetProperty(name, SwInst)!.SetValue(sender, value);
		var sendInv = new GamerFarm.Core.InventoryContents { Complete = true };
		void SPut(ulong asset, string cls, string name) {
			sendInv.Assets.Add(System.Text.Json.JsonDocument.Parse($"{{\"assetid\":\"{asset}\",\"classid\":\"{cls}\",\"instanceid\":\"0\",\"amount\":\"1\"}}").RootElement);
			sendInv.Descriptions[cls + "_0"] = System.Text.Json.JsonDocument.Parse($"{{\"classid\":\"{cls}\",\"instanceid\":\"0\",\"type\":\"Team Fortress 2 Trading Card\",\"name\":\"{name}\",\"market_hash_name\":\"440-{name}\",\"market_fee_app\":\"440\",\"tradable\":1,\"tags\":[{{\"category\":\"item_class\",\"internal_name\":\"item_class_2\"}}]}}").RootElement;
		}
		SPut(1, "10", "Card10"); SPut(2, "10", "Card10"); SPut(3, "10", "Card10"); SPut(6, "30", "Card30"); SPut(7, "30", "Card30"); SPut(8, "30", "Card30");
		GamerFarm.Core.SparePrices.Keep(new GamerFarm.Core.SparePrices.Game(440, 1, DateTime.UtcNow.Ticks, new() {
			["440-Card10"] = new(5, GamerFarm.Core.SpareKind.Card), ["440-Card30"] = new(5, GamerFarm.Core.SpareKind.Card),
			["440-Card40"] = new(6, GamerFarm.Core.SpareKind.Card), ["440-Card50"] = new(5, GamerFarm.Core.SpareKind.Card) }));
		var sentOffers = new List<(ulong Partner, string Token, List<GamerFarm.Core.Looting.Item> Give, List<GamerFarm.Core.Looting.Item> Take, string Note)>();
		TimeSpan? holdIs = TimeSpan.Zero;
		bool phone = false;
		int offerState = GamerFarm.Core.TradeOffers.Active;
		List<GamerFarm.Core.TradeOffers.Item> madeGet = [Ci(901, 40, "Card40")];
		var cancelled = new List<ulong>();
		var confirmed = new List<ulong>();
		Seam("ReadInventory", (Func<CancellationToken, Task<GamerFarm.Core.InventoryContents?>>) (_ => Task.FromResult<GamerFarm.Core.InventoryContents?>(sendInv)));
		Seam("ReadOffers", (Func<CancellationToken, Task<List<GamerFarm.Core.TradeOffers.Offer>?>>) (_ => Task.FromResult<List<GamerFarm.Core.TradeOffers.Offer>?>([])));
		Seam("ReadHold", (Func<ulong, string, CancellationToken, Task<TimeSpan?>>) ((_, _, _) => Task.FromResult(holdIs)));
		Seam("Send", (Func<ulong, string, List<GamerFarm.Core.Looting.Item>, List<GamerFarm.Core.Looting.Item>, string, CancellationToken, Task<GamerFarm.Core.Looting.SwapSent>>) ((p, t, g, k, n, _) => {
			sentOffers.Add((p, t, g, k, n));
			return Task.FromResult(new GamerFarm.Core.Looting.SwapSent(true, 9000 + (ulong) sentOffers.Count, phone, "sent"));
		}));
		Seam("ReadOffer", (Func<ulong, CancellationToken, Task<(bool, GamerFarm.Core.TradeOffers.Offer?)>>) ((id, _) =>
			Task.FromResult<(bool, GamerFarm.Core.TradeOffers.Offer?)>((true, new GamerFarm.Core.TradeOffers.Offer(id, YouId, offerState, true, null, [Ci(1, 10, "Card10")], madeGet)))));
		bool canConfirm = false;
		Seam("ConfirmOffer", (Func<ulong, CancellationToken, Task<bool>>) ((id, _) => { if (canConfirm) confirmed.Add(id); return Task.FromResult(canConfirm); }));
		Seam("Cancel", (Func<ulong, CancellationToken, Task<bool>>) ((id, _) => { cancelled.Add(id); return Task.FromResult(true); }));
		Seam("PriceCard", (Func<string, int, CancellationToken, Task>) ((_, _, _) => Task.CompletedTask));
		Seam("NameOf", (Func<ulong, CancellationToken, Task<string>>) ((_, _) => Task.FromResult("Partner")));
		Seam("DayOpen", (Func<bool>) (() => true));
		MethodInfo look = cst.GetMethod("LookAsync", SwInst)!;
		async Task<string> Look(DateTime at) => ((GamerFarm.Core.Said) await (Task<GamerFarm.Core.Said>) look.Invoke(sender, [at, CancellationToken.None])!).ToEnglish();
		DateTime t0s = DateTime.Today.AddHours(10).ToUniversalTime();   // mid-morning here: the looks below stay in one local day
		GamerFarm.Core.CardExchange.Remember([sendMatch with { Made = t0s }, recvMatch with { Id = "999999999999", Made = t0s }]);
		long mark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		string first = await Look(t0s);
		var sentLedger = GamerFarm.Core.CardExchange.Ledger.Load(sBot.Name);
		Check("swap send: one offer, to the partner with its trade token, the match's note, our copies for theirs, one for one",
			sentOffers.Count == 1 && sentOffers[0] is { Partner: YouId, Token: "Tok12345", Note: "gamer.farm card swap #dddddddddddd" }
			&& sentOffers[0].Give.Select(i => i.AssetId).SequenceEqual([1UL, 6UL]) && sentOffers[0].Take.Select(i => i.AssetId).SequenceEqual([901UL, 902UL])
			&& sentOffers[0].Give.All(i => i is { App: 753, Context: 6, Amount: 1 }), first);
		Check("swap send: noted as sent with its offer, counted for today", sentLedger.Of("dddddddddddd") is { State: "sent", Offer: 9001 } && sentLedger.DoneToday(t0s) == 1);
		Check("swap send: the log says it went and both prices", Log.Since(mark).Any(e => e.Said.ToEnglish() == "card swap · offer sent to Partner · 2 card(s) each way")
			&& Log.Since(mark).Any(e => e.Said.ToEnglish() == "card swap · you give 0.10 USD · you get 0.11 USD"),
			string.Join(" | ", Log.Since(mark).Select(e => e.Said.ToEnglish())));
		await Look(t0s.AddMinutes(10));
		Check("swap send: the match it was handed as the receiver is never sent from this side", sentOffers.Count == 1);

		// The offer out: followed up - through, or taken back after 2 days.
		offerState = 3;
		await Look(t0s.AddMinutes(40));
		Check("swap send: the partner accepted → noted done", sentLedger.Of("dddddddddddd") is { State: "done" });
		GamerFarm.Core.CardExchange.Remember([sendMatch with { Id = "a00000000001", Made = t0s }]);
		await Look(t0s.AddMinutes(50));
		offerState = GamerFarm.Core.TradeOffers.Active;
		await Look(t0s.AddDays(2).AddMinutes(60));
		Check("swap send: an offer nobody accepted in 2 days is taken back", cancelled.SequenceEqual([9002UL]) && sentLedger.Of("a00000000001") is { State: "dropped" });

		// Limits: a day's cap, spacing, a held trade, a partner that sent a bad offer, scam watch.
		sBot.Cfg.CardSwapsPerDay = 2;
		GamerFarm.Core.CardExchange.Remember([sendMatch with { Id = "a00000000002", Made = t0s }]);
		string capped = await Look(t0s.AddMinutes(70));
		Check("swap send: \"Swaps a day, at most\" 2 and 2 sent → no more today", capped.Contains("the most for a day", StringComparison.Ordinal) && sentOffers.Count == 2, capped);
		sBot.Cfg.CardSwapsPerDay = 5;
		sentLedger.Counted(t0s.AddMinutes(70), TimeSpan.FromMinutes(60));
		string spaced = await Look(t0s.AddMinutes(80));
		Check("swap send: spaced out - nothing before the next one is due", spaced.StartsWith("next swap from about", StringComparison.Ordinal) && sentOffers.Count == 2, spaced);
		holdIs = TimeSpan.FromDays(15);
		await Look(t0s.AddMinutes(140));
		Check("swap send: the trade would be held → skipped, nothing sent", sentOffers.Count == 2 && sentLedger.Of("a00000000002") is { State: "dropped" });
		holdIs = TimeSpan.Zero;
		sentLedger.Change(l => l.Blocked.Add(YouId));
		GamerFarm.Core.CardExchange.Remember([sendMatch with { Id = "a00000000003", Made = t0s }]);
		await Look(t0s.AddMinutes(150));
		Check("swap send: never with an account that once sent a bad offer", sentOffers.Count == 2 && sentLedger.Of("a00000000003") == null);
		sentLedger.Change(l => l.Blocked.Clear());
		phone = true;
		offerState = GamerFarm.Core.TradeOffers.NeedsConfirmation;
		mark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		await Look(t0s.AddMinutes(160));
		Check("swap send: no authenticator here → the offer waits for your phone, and the log says so", sentOffers.Count == 3 && confirmed.Count == 0 && cancelled.Count == 1
			&& Log.Since(mark).Any(e => e.Said.ToEnglish() == "card swap · confirm the offer to Partner on your phone"));
		sBot.Cfg.CardSwapSkipHeld = false;
		holdIs = null;
		canConfirm = true;
		GamerFarm.Core.CardExchange.Remember([sendMatch with { Id = "a00000000004", Made = t0s }]);
		sentLedger.Change(l => l.NextAt = 0);
		await Look(t0s.AddMinutes(170));
		Check("swap send: \"Skip swaps Steam would hold\" off → the hold isn't even asked", sentOffers.Count == 4);
		Check("swap send: with the authenticator here, the offer Steam made is checked to be the match, then confirmed", confirmed.SequenceEqual([9004UL]));
		// The offer Steam made asks the partner for something else than gamer.mom said: never confirmed, taken back, partner blocked.
		madeGet = [Ci(901, 40, "Card40", "Team Fortress 2 Foil Trading Card")];
		sBot.Cfg.CardSwapsPerDay = 10;
		GamerFarm.Core.CardExchange.Remember([sendMatch with { Id = "a00000000005", Made = t0s }]);
		sentLedger.Change(l => l.NextAt = 0);
		await Look(t0s.AddMinutes(180));
		Check("swap send: the offer made isn't the match (a foil where a card was paired) → not confirmed, taken back, that partner blocked",
			(sentOffers.Count == 5) && confirmed.SequenceEqual([9004UL]) && cancelled.Contains(9005UL) && sentLedger.IsBlocked(YouId) && sentLedger.Of("a00000000005") is { State: "bad" });
		GamerFarm.Core.Switches.Set(sBot, GamerFarm.Core.Switches.Swaps, false);
		await sBot.DisposeAsync();

		// ── the receiving side, inside the trade loop ──
		GamerFarm.Core.CardExchange.Ledger.Reset();
		var rBot = new GamerFarm.Core.Bot("harness-swaprecv", new GamerFarm.Config.BotConfig());
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(rBot, MeId);
		typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(rBot, SteamKit2.ECurrencyCode.USD);
		GamerFarm.Core.Switches.Set(rBot, GamerFarm.Core.Switches.Swaps, true);
		var rTrades = new GamerFarm.Modules.Trading(rBot);
		Type rt = typeof(GamerFarm.Modules.Trading);
		rt.GetProperty("ReadCards", SwInst)!.SetValue(rTrades, (Func<CancellationToken, Task<GamerFarm.Core.InventoryContents?>>) (_ => Task.FromResult<GamerFarm.Core.InventoryContents?>(sendInv)));
		rt.GetProperty("PriceCard", SwInst)!.SetValue(rTrades, (Func<string, int, CancellationToken, Task>) ((_, _, _) => Task.CompletedTask));
		rt.GetProperty("ReadOffers", SwInst)!.SetValue(rTrades, (Func<CancellationToken, Task<List<GamerFarm.Core.TradeOffers.Offer>?>>) (_ => Task.FromResult<List<GamerFarm.Core.TradeOffers.Offer>?>([])));
		MethodInfo judge = rt.GetMethod("ExchangeJudgeNowAsync", SwInst)!;
		async Task<bool?> Judge(GamerFarm.Core.TradeOffers.Offer o) {
			object task = judge.Invoke(rTrades, [o, CancellationToken.None])!;
			await (Task) task;
			object result = task.GetType().GetProperty("Result")!.GetValue(task)!;
			return (bool?) result.GetType().GetField("Item1")!.GetValue(result);
		}
		var rMatch = new GamerFarm.Core.CardExchange.Match("abcabcabcabc", DateTime.UtcNow, MeId, YouId, false, "", [new(440, 10, "440-Card10", 1, 5, 40, "440-Card40", 901, 6)]);
		GamerFarm.Core.CardExchange.Remember([rMatch]);
		GamerFarm.Core.TradeOffers.Offer ROffer(ulong id, List<GamerFarm.Core.TradeOffers.Item> giving, List<GamerFarm.Core.TradeOffers.Item> receiving) =>
			new(id, YouId, GamerFarm.Core.TradeOffers.Active, false, null, giving, receiving, 0, "gamer.farm card swap #abcabcabcabc");
		Check("swap receive: an offer with the note, on an account with swaps on, is a swap offer", (bool) rt.GetMethod("IsExchangeOffer", SwInst)!.Invoke(rTrades, [ROffer(1, [], [])])!);
		Check("swap receive: what was paired, fine for the sets and the prices → accept",
			await Judge(ROffer(71, [Ci(1, 10, "Card10")], [Ci(901, 40, "Card40")])) == true);
		var heldSwaps = (HashSet<ulong>) rt.GetField("_heldSwaps", SwInst)!.GetValue(rTrades)!;
		var unknownOffer = new GamerFarm.Core.TradeOffers.Offer(76, YouId, GamerFarm.Core.TradeOffers.Active, false, null, [Ci(1, 10, "Card10")], [Ci(901, 40, "Card40")], 0, "gamer.farm card swap #0123456789ab");
		Check("swap receive: a match this copy hasn't been handed yet → it waits (and asks gamer.mom), not left for you", await Judge(unknownOffer) == null && !heldSwaps.Contains(76));
		mark = Log.Recent(1).LastOrDefault()?.Seq ?? 0;
		bool? badVerdict = await Judge(ROffer(72, [Ci(1, 10, "Card10"), Ci(6, 30, "Card30")], [Ci(901, 40, "Card40"), Ci(902, 50, "Card50")]));
		var rLedger = GamerFarm.Core.CardExchange.Ledger.Load(rBot.Name);
		Check("swap receive: asks for more than was paired → never accepted or declined, left for you, partner blocked, gamer.mom to be told",
			(badVerdict == null) && heldSwaps.Contains(72) && rLedger.IsBlocked(YouId) && rLedger.PendingReports().SequenceEqual([$"abcabcabcabc|{YouId}"])
			&& Log.Since(mark).Any(e => e.Said.ToEnglish().StartsWith("card swap offer ", StringComparison.Ordinal) && e.Said.ToEnglish().Contains("isn't what was paired", StringComparison.Ordinal)));
		Check("swap receive: after that, even a good offer from that account is left for you", await Judge(ROffer(73, [Ci(1, 10, "Card10")], [Ci(901, 40, "Card40")])) == null && heldSwaps.Contains(73));
		rLedger.Change(l => { l.Blocked.Clear(); l.Reports.Clear(); l.Records.Clear(); });
		GamerFarm.Core.SparePrices.Keep(new GamerFarm.Core.SparePrices.Game(440, 1, DateTime.UtcNow.Ticks, new() {
			["440-Card10"] = new(9, GamerFarm.Core.SpareKind.Card), ["440-Card40"] = new(6, GamerFarm.Core.SpareKind.Card) }));
		rBot.Cfg.CardSwapMaxLoss = 0.01f;
		Check("swap receive: worth 3 cents less than it gives, limit 1 cent → declined", await Judge(ROffer(74, [Ci(1, 10, "Card10")], [Ci(901, 40, "Card40")])) == false);
		rBot.Cfg.CardSwapsPerDay = 1;
		rLedger.Counted(DateTime.UtcNow, TimeSpan.Zero);
		Check("swap receive: today's swaps done → it waits, never declined for that", await Judge(ROffer(75, [Ci(1, 10, "Card10")], [Ci(901, 40, "Card40")])) == null && !heldSwaps.Contains(75));
		GamerFarm.Core.Switches.Set(rBot, GamerFarm.Core.Switches.Swaps, false);
		Check("swap receive: swaps off → an offer with the note is an ordinary offer", !(bool) rt.GetMethod("IsExchangeOffer", SwInst)!.Invoke(rTrades, [ROffer(1, [], [])])!);
		await rBot.DisposeAsync();
		GamerFarm.Core.SparePrices.Reset();

		// ── talking to gamer.mom, with a pretend one ──
		GamerFarm.Core.CardExchange.Ledger.Reset();
		string sentFile = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "cardswaps.json");
		File.Delete(sentFile);
		var site = new FakeSwapSite();
		using var siteHttp = new HttpClient(site);
		var yBot = new GamerFarm.Core.Bot("harness-swapsync", new GamerFarm.Config.BotConfig());
		typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(yBot, MeId);
		List<GamerFarm.Core.Bot> fleet = [yBot];
		int built = 0;
		Func<GamerFarm.Core.Bot, CancellationToken, Task<System.Text.Json.Nodes.JsonObject?>> build = (b, _) => {
			built++;
			return Task.FromResult<System.Text.Json.Nodes.JsonObject?>(GamerFarm.Core.CardExchange.AccountJson(b.SteamId, "Tok12345", 1, true, 0, false, [], []));
		};
		DateTime y0 = DateTime.UtcNow;
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, build, y0, CancellationToken.None);
		Check("swap sync: no account with swaps on and nothing listed → gamer.mom isn't contacted at all", site.Bodies.Count == 0);
		GamerFarm.Core.Switches.Set(yBot, GamerFarm.Core.Switches.Swaps, true);
		site.Reply = replyJson;
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, build, y0, CancellationToken.None);
		var firstBody = System.Text.Json.Nodes.JsonNode.Parse(site.Bodies[0])!.AsObject();
		Check("swap sync: turned on → the list goes: the install's number, the version, op sync, the account - and nothing else",
			(site.Bodies.Count == 1) && firstBody.Select(k => k.Key).SequenceEqual(["id", "v", "op", "acc"]) && (firstBody["op"]!.ToString() == "sync")
			&& (firstBody["id"]!.ToString() == GamerFarm.Core.UserCount.InstallId()) && (firstBody["acc"]!.AsArray().Count == 1)
			&& !site.Bodies[0].Contains("harness-swapsync", StringComparison.Ordinal) && site.Urls[0] == GamerFarm.Core.CardExchange.Endpoint, site.Bodies[0]);
		Check("swap sync: the matches come back for this account", GamerFarm.Core.CardExchange.MatchesOf(MeId).Count == 1);
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, build, y0.AddHours(1), CancellationToken.None);
		Check("swap sync: an hour later → only asks for its matches, no list (one goes every 12 hours or so)", (site.Bodies.Count == 2) && !site.Bodies[1].Contains("\"acc\"", StringComparison.Ordinal) && (built == 1));
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, build, y0.AddHours(14), CancellationToken.None);
		Check("swap sync: 14 hours later → a fresh list", site.Bodies[2].Contains("\"acc\"", StringComparison.Ordinal) && (built == 2));
		site.Reply = "{\"m\":[],\"up\":false,\"wait\":7200}";
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, build, y0.AddHours(40), CancellationToken.None);
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, build, y0.AddHours(41), CancellationToken.None);
		Check("swap sync: gamer.mom says wait 2 hours → no list until then", site.Bodies[3].Contains("\"acc\"", StringComparison.Ordinal) && !site.Bodies[4].Contains("\"acc\"", StringComparison.Ordinal));
		site.Reply = "{\"m\":[],\"up\":true,\"wait\":0}";
		GamerFarm.Core.CardExchange.Ledger.Load(yBot.Name).Change(l => l.Reports.Add("abcabcabcabc|" + YouId));
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, build, y0.AddHours(42), CancellationToken.None);
		Check("swap sync: a bad offer is reported (the match, and this account as its receiver) and not again once gamer.mom has it",
			site.Bodies.Any(b => b.Contains("\"op\":\"bad\"", StringComparison.Ordinal) && b.Contains("\"m\":\"abcabcabcabc\"", StringComparison.Ordinal) && b.Contains($"\"s\":\"{MeId}\"", StringComparison.Ordinal))
			&& GamerFarm.Core.CardExchange.Ledger.Load(yBot.Name).PendingReports().Count == 0);
		List<GamerFarm.Core.CardExchange.GameRow> bigRows = [.. Enumerable.Range(1, 400).Select(g => new GamerFarm.Core.CardExchange.GameRow((uint) g, 9, 0,
			[.. Enumerable.Range(1, 15).Select(c => new GamerFarm.Core.CardExchange.CardRow((ulong) ((g * 100) + c), 3, 5, new string('x', 100), [1, 2]))]))];
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, (b, _) => Task.FromResult<System.Text.Json.Nodes.JsonObject?>(
			GamerFarm.Core.CardExchange.AccountJson(b.SteamId, "Tok12345", 1, true, 0, false, [], bigRows)), y0.AddHours(60), CancellationToken.None);
		Check("swap sync: a list bigger than gamer.mom takes (256 KB) is cut down, games from the end", System.Text.Encoding.UTF8.GetByteCount(site.Bodies[^1]) <= 240 * 1024
			&& site.Bodies[^1].Contains("\"g\":[[1,", StringComparison.Ordinal), $"{site.Bodies[^1].Length} bytes");
		GamerFarm.Core.Switches.Set(yBot, GamerFarm.Core.Switches.Swaps, false);
		int before = site.Bodies.Count;
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, build, y0.AddHours(43), CancellationToken.None);
		Check("swap sync: turned off → an empty list goes at once (gamer.mom deletes the SteamID and trade link), and no matches are kept",
			(site.Bodies.Count == before + 1) && site.Bodies[^1].Contains("\"acc\":[]", StringComparison.Ordinal) && (GamerFarm.Core.CardExchange.MatchesOf(MeId).Count == 0));
		await GamerFarm.Core.CardExchange.SyncAsync(siteHttp, fleet, build, y0.AddHours(44), CancellationToken.None);
		Check("swap sync: after that, nothing more is sent", site.Bodies.Count == before + 1);
		await yBot.DisposeAsync();
		File.Delete(sentFile);
		GamerFarm.Core.CardExchange.Remember([]);
		Tidy();
		GamerFarm.Core.SparePrices.Reset();

		if (pricesBefore == null) {
			File.Delete(pricesFile);
		} else {
			File.WriteAllText(pricesFile, pricesBefore);
		}

		GamerFarm.Log.Suppressed = false;
	}
}

/// <summary>
/// The five switches turned on through a preview (Spare items, Steam Points, Open in Steam, buying cards, card swaps) the
/// same way everywhere, and card swaps, buying cards and spare items side by side: a missing card a paired swap brings is
/// waited for, cards promised to a swap or bought for a badge stay put, and each keeps its own daily limit. Fakes only.
/// </summary>
static class SwitchesTogetherChecks {
	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-together-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		string repo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..");
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");
		List<GamerFarm.Core.Bot> made = [];
		const ulong MeId = 76561198000000301UL, YouId = 76561198000000402UL;

		GamerFarm.Core.Bot NewBot(string name, GamerFarm.Config.BotConfig? cfg = null, SteamKit2.ECurrencyCode currency = SteamKit2.ECurrencyCode.USD) {
			var bot = new GamerFarm.Core.Bot(name, cfg ?? new GamerFarm.Config.BotConfig());
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(bot, MeId);
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(bot, currency);
			made.Add(bot);
			return bot;
		}

		try {
			// ── one table of switches, the same words everywhere ──
			var all = GamerFarm.Core.Switches.All;
			Check("switches: five, each turned on through its preview - Spare items, Steam Points, Open in Steam, buying cards, card swaps",
				all.Select(static k => k.Setting).SequenceEqual(["SpareItems", "SpendPoints", "SteamOpenButton", "BuyCards", "CardSwaps"])
				&& all.Select(static k => k.Command).SequenceEqual(["spare", "points", "steam", "buy", "swaps"]));
			Check("switches: the API's word for each, and its setting's name, both name it; anything else names nothing",
				all.All(static k => (GamerFarm.Core.Switches.FeatureOfWord(k.Word) == k.Setting) && (GamerFarm.Core.Switches.FeatureOfWord(k.Setting) == k.Setting)
					&& (GamerFarm.Core.Switches.FeatureOf(k.Setting.ToLowerInvariant()) == k.Setting) && (GamerFarm.Core.Switches.FeatureOf(k.Word) == null))
				&& (GamerFarm.Core.Switches.FeatureOfWord("gems") == null) && (GamerFarm.Core.Switches.FeatureOfWord("") == null));

			string app = Src("src/GamerFarm/wwwroot/app.js");
			var rows = System.Text.RegularExpressions.Regex.Matches(app,
				@"^  (\w+): \{\n    word: '(\w+)',\n    title: \(\) => t\('[^\n]+'\),\n    intro: \(\) => t\([^\n]+\),\n    html: \(d\) => (\w+)\(d\),\n  \},$",
				System.Text.RegularExpressions.RegexOptions.Multiline).Select(static m => (Setting: m.Groups[1].Value, Word: m.Groups[2].Value, Html: m.Groups[3].Value)).ToList();
			Check("dashboard: one table of pop-ups (SWITCH_POPUPS), a row for each switch with its word, title, first line and drawing",
				rows.Select(static r => (r.Setting, r.Word)).SequenceEqual(all.Select(static k => (k.Setting, k.Word)))
				&& rows.All(r => app.Contains($"function {r.Html}(d) {{", StringComparison.Ordinal)), string.Join(", ", rows));
			string confirm = app[app.IndexOf("function confirmSwitch(", StringComparison.Ordinal)..];
			confirm = confirm[..confirm.IndexOf("\n}\n", StringComparison.Ordinal)];
			Check("dashboard: the pop-up asks the preview by its row's word and draws it with its row's drawing - no chain of names",
				confirm.Contains("/switch/${pop.word}/preview", StringComparison.Ordinal) && confirm.Contains("pop.html(r.data)", StringComparison.Ordinal)
				&& !confirm.Contains("name ===", StringComparison.Ordinal) && !confirm.Contains("d.Kind", StringComparison.Ordinal)
				&& !app.Contains("CONFIRMED_ON", StringComparison.Ordinal) && app.Contains("if (SWITCH_POPUPS[name] && settingsTarget !== GLOBAL) {", StringComparison.Ordinal), confirm);

			// Each switch: on in the settings alone is put back off; the console shows the preview and the word that turns it on;
			// that word turns it on; the preview's numbers say which pop-up they're for; off is off.
			var mgr = new GamerFarm.Core.BotManager(new GamerFarm.Config.GlobalConfig { WebEnabled = false });
			var managed = (System.Collections.Concurrent.ConcurrentDictionary<string, GamerFarm.Core.Bot>) typeof(GamerFarm.Core.BotManager)
				.GetField("_bots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(mgr)!;
			var sw = NewBot("sw-five", new GamerFarm.Config.BotConfig { CraftBadges = true });
			managed[sw.Name] = sw;
			foreach (var k in all) {
				typeof(GamerFarm.Config.BotConfig).GetProperty(k.Setting)!.SetValue(sw.Cfg, true);
				bool settled = GamerFarm.Core.Switches.Settle(sw.Cfg, sw.Name);
				Check($"switch {k.Word}: on in the settings without its preview goes back off",
					settled && !(bool) typeof(GamerFarm.Config.BotConfig).GetProperty(k.Setting)!.GetValue(sw.Cfg)! && !GamerFarm.Core.Switches.IsOn(sw, k.Setting));
				string asked = await Commands.RunAsync(mgr, $"set sw-five {k.Setting} on");
				Check($"switch {k.Word}: 'set sw-five {k.Setting} on' shows what it would do and the word that turns it on, and leaves it off",
					asked.Contains($"To turn it on, type: {k.Command} on sw-five", StringComparison.Ordinal) && !GamerFarm.Core.Switches.IsOn(sw, k.Setting), asked);
				(string text, object data) = await GamerFarm.Core.SwitchPreview.LookAsync(sw, k.Setting, CancellationToken.None);
				Check($"switch {k.Word}: its preview has the console's text and the pop-up's numbers for the right pop-up",
					text.Length > 0 && (string?) data.GetType().GetProperty("Kind")?.GetValue(data) == k.Word, $"{data.GetType().Name}");
				string on = await Commands.RunAsync(mgr, $"{k.Command} on sw-five");
				Check($"switch {k.Word}: '{k.Command} on sw-five' turns it on - the switch and its go-ahead", GamerFarm.Core.Switches.IsOn(sw, k.Setting), on);
				Check($"switch {k.Word}: asked again once it's on, 'set' says it's on", (await Commands.RunAsync(mgr, $"set sw-five {k.Setting} on")).EndsWith($"{k.Setting} = on", StringComparison.Ordinal));
				GamerFarm.Core.Switches.Set(sw, k.Setting, false);
				Check($"switch {k.Word}: off is off, and stays off after the settings are settled",
					!GamerFarm.Core.Switches.IsOn(sw, k.Setting) && !GamerFarm.Core.Switches.Settle(sw.Cfg, sw.Name) && !GamerFarm.Core.Switches.IsOn(sw, k.Setting));
			}

			// ── what a missing card costs by a swap ──
			GamerFarm.Core.CardExchange.Ledger.Reset();
			var sc = NewBot("sw-cost");
			var match = new GamerFarm.Core.CardExchange.Match("c0c0c0c0c0c0", DateTime.UtcNow, MeId, YouId, true, "Tok12345", [
				new(100, 1, "100-Card 1", 11, 3, 5, "100-Card 5", 99, 9)]);
			GamerFarm.Core.CardExchange.Remember([match]);
			long? Cost(string hash = "100-Card 5", uint game = 100, DateTime? at = null) => GamerFarm.Core.CardExchange.CostOf(sc, game, hash, at ?? DateTime.UtcNow);
			Check("swap cost: card swaps off - no swap, so it's bought", Cost() == null);
			GamerFarm.Core.Switches.Set(sc, GamerFarm.Core.Switches.Swaps, true);
			Check("swap cost: a match gamer.mom made, no offer out yet - what it brings is only the partner's word, so it's bought", Cost() == null);
			GamerFarm.Core.CardExchange.Ledger.Load(sc.Name).SetState(match.Id, "sent", YouId, DateTime.UtcNow, 777);
			Check("swap cost: an offer out that this account hasn't checked yet - not sure, so it's bought", Cost() == null);
			GamerFarm.Core.CardExchange.Ledger.Load(sc.Name).SetGets(match.Id, ["100-Card 5"]);
			Check("swap cost: its offer is out and checked, the card coming by Steam's own name - 0, it's on the way (buying it would be a second copy)", Cost() == 0);
			Check("swap cost: a card that offer doesn't bring, or the same name in another game - no swap", Cost("100-Card 4") == null && Cost(game: 200) == null);
			GamerFarm.Core.CardExchange.Ledger.Load(sc.Name).SetState(match.Id, "dropped", YouId, DateTime.UtcNow);
			Check("swap cost: a match that didn't happen - no swap", Cost() == null);
			GamerFarm.Core.CardExchange.Ledger.Reset();
			File.Delete(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "cardswaps-sw-cost.json"));
			GamerFarm.Core.Switches.Set(sc, GamerFarm.Core.Switches.Swaps, true);
			GamerFarm.Core.CardExchange.Ledger.Load(sc.Name).SetState(match.Id, "sent", YouId, DateTime.UtcNow, 777, ["100-Card 5"]);
			Check("swap cost: checked and on its way - 0", Cost() == 0);
			GamerFarm.Core.CardExchange.Ledger.Load(sc.Name).Change(l => l.Blocked.Add(YouId));
			Check("swap cost: a partner that once sent a bad offer - no swap", Cost() == null);
			GamerFarm.Core.CardExchange.Ledger.Load(sc.Name).Change(l => l.Blocked.Clear());
			GamerFarm.Modules.BuyLedger.Of(sc.Name).Add(new GamerFarm.Modules.BuyLedger.Entry(DateTime.UtcNow.AddHours(-1), 9, 1, 100, "100-Card 2"));
			Check("swap cost: a game it bought cards of lately isn't swapped from - no swap coming", Cost() == null);
			File.Delete(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "buy-sw-cost.json"));
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			Check("swap cost: buying cards asks card swapping itself", GamerFarm.Modules.SwapCost.Current is GamerFarm.Core.CardExchange.BuyCosts);

			// ── the buy plan, asking card swapping as it really does ──
			GamerFarm.Modules.CardMarket.Book Usd(long price) => new(price, 1, 10, [(price, 10)]);
			FakeCardMarket Market() {
				var m = new FakeCardMarket { Wallet = new(1000, 1, false, 0) };
				var cards = Enumerable.Range(1, 5).Select(i => $"100-Card {i}").ToList();
				m.Sets[100] = new GamerFarm.Modules.CardSet(100, "Hundred", cards, cards.ToDictionary(static c => c, static _ => 9));   // the search said what the market asks: a price that moved half again is passed over (1.8.2)
				m.Held[100] = new() { ["100-Card 1"] = 2, ["100-Card 2"] = 1, ["100-Card 3"] = 1, ["100-Card 4"] = 1 };
				m.Levels[100] = 1;
				foreach (string c in cards) {
					m.Books[c] = Usd(9);
				}
				return m;
			}
			void Prices(int giveCents) => GamerFarm.Core.SparePrices.Keep(new GamerFarm.Core.SparePrices.Game(100, 1, DateTime.UtcNow.Ticks, new() {
				["100-Card 1"] = new(giveCents, GamerFarm.Core.SpareKind.Card) }));
			async Task<GamerFarm.Modules.BuyPlan> Plan(GamerFarm.Core.Bot bot) => await GamerFarm.Modules.BuyPlan.MakeAsync(new GamerFarm.Config.BotConfig { CraftBadges = true, BuyMaxLevelPrice = 1, SellSetsForLevels = false, BuyFullSets = false }, Market(),
				GamerFarm.Modules.SwapCost.Current, new GamerFarm.Modules.BuyLedger(Path.Combine(root, "config", "state", "buy-plan-" + Guid.NewGuid().ToString("N") + ".json")),
				bot, DateTime.UtcNow, CancellationToken.None);
			Prices(3);
			var waits = await Plan(sc);
			Check("buy plan: a swap offer out and checked brings the missing card - it waits for the swap, buys nothing of that set",
				waits.Steps.Count == 0 && waits.Notes.Any(static n => n.Contains("waiting for a card swap for Card 5", StringComparison.Ordinal)), string.Join("; ", waits.Notes));
			GamerFarm.Core.CardExchange.Ledger.Load(sc.Name).SetGets(match.Id, []);
			Check("buy plan: a swap that isn't checked to bring it - it's bought", (await Plan(sc)).Steps.SelectMany(static s => s.Cards).Select(static c => c.Hash).SequenceEqual(["100-Card 5"]));
			GamerFarm.Core.CardExchange.Ledger.Load(sc.Name).SetGets(match.Id, ["100-Card 5"]);
			GamerFarm.Core.Switches.Set(sc, GamerFarm.Core.Switches.Swaps, false);
			Prices(3);
			Check("buy plan: card swaps off on this account - it's bought", (await Plan(sc)).Steps.Count == 1);
			GamerFarm.Core.Switches.Set(sc, GamerFarm.Core.Switches.Swaps, true);
			GamerFarm.Core.CardExchange.Remember([]);
			Check("buy plan: no match brings it (gamer.mom paired nothing) - it's bought", (await Plan(sc)).Steps.Count == 1);
			GamerFarm.Core.CardExchange.Remember([match]);
			GamerFarm.Core.SparePrices.Reset();
			Check("buy plan: the swap's offer is out and checked - never bought a second time, priced or not", (await Plan(sc)).Steps.Count == 0);

			// ── cards promised to a swap are never sold ──
			var promisedNow = GamerFarm.Core.CardExchange.NotForSale(sc, [42UL], DateTime.UtcNow);
			Check("not for sale: what's in a waiting trade, and this account's card promised to an open swap", promisedNow.SetEquals([42UL, 11UL]));
			Check("not for sale: 'sell' and spare items both keep them back",
				Src("src/GamerFarm/Core/Seller.cs").Split("CardExchange.NotForSale(bot, waiting, DateTime.UtcNow)").Length == 3
				&& Src("src/GamerFarm/Core/SpareRun.cs").Contains("CardExchange.NotForSale(bot, promised, DateTime.UtcNow)", StringComparison.Ordinal));

			// ── cards bought for a badge stay for the craft ──
			var bb = NewBot("sw-bought");
			var ledger = GamerFarm.Modules.BuyLedger.Of(bb.Name);
			ledger.Add(new GamerFarm.Modules.BuyLedger.Entry(DateTime.UtcNow.AddHours(-2), 9, 1, 100, "100-Card 5"));
			ledger.Add(new GamerFarm.Modules.BuyLedger.Entry(DateTime.UtcNow.AddDays(-31), 9, 1, 570, "570-Old"));
			ledger.Add(new GamerFarm.Modules.BuyLedger.Entry(DateTime.UtcNow.AddDays(-1), 9, 1, 730, "730-Pending", Pending: true));
			var bought = GamerFarm.Core.CardExchange.BoughtGames(bb.Name, DateTime.UtcNow);
			Check("bought for a badge: games bought in the last month and not crafted since (an unanswered purchase too) - not one from 31 days ago", bought.SetEquals([100U, 730U]), string.Join(",", bought));
			var rules = GamerFarm.Core.CardExchange.RulesOf(bb, DateTime.UtcNow);
			GamerFarm.Core.CardExchange.OwnCard Own(ulong asset, ulong cls, uint game) => new(asset, cls, game, $"{game}-Card {cls}", $"Card {cls}", true, 1);
			List<GamerFarm.Core.CardExchange.OwnCard> mine = [Own(1, 1, 100), Own(2, 1, 100), Own(3, 2, 100), Own(4, 1, 440), Own(5, 1, 440), Own(6, 2, 440)];
			var none = new HashSet<ulong>();
			var give = GamerFarm.Core.CardExchange.Giveable(mine, none, rules);
			var list = GamerFarm.Core.CardExchange.BuildList(mine, none, rules, _ => 5, _ => 5, _ => 1);
			Check("swaps: a game it bought cards of for a badge isn't offered - not on the list gamer.mom pairs from; other games are",
				give.Keys.All(static k => k.Game != 100) && give.Keys.Any(static k => k.Game == 440) && list.Select(static r => r.Game).SequenceEqual([440U]));
			var sendMatch = new GamerFarm.Core.CardExchange.Match("d0d0d0d0d0d0", DateTime.UtcNow, MeId, YouId, true, "Tok12345", [
				new(100, 1, "100-Card 1", 1, 5, 3, "100-Card 3", 91, 5), new(440, 1, "440-Card 1", 4, 5, 3, "440-Card 3", 92, 5)]);
			var chosen = GamerFarm.Core.CardExchange.Choose(sendMatch, mine, none, rules, _ => 5, 1, out _, out _);
			Check("swaps: sending, a pair from a game it bought cards of is left out; the rest goes", chosen.Select(static c => c.Pair.Game).SequenceEqual([440U]));
			GamerFarm.Core.TradeOffers.Item Ci(ulong asset, ulong cls, uint game) =>
				new(753, "6", asset, cls, 0, 1, "Some Game Trading Card", $"Card {cls}", game, true, "", $"{game}-Card {cls}");
			var recvMatch = sendMatch with { Id = "e0e0e0e0e0e0", Send = false };
			var offer = new GamerFarm.Core.TradeOffers.Offer(5, YouId, GamerFarm.Core.TradeOffers.Active, false, null, [Ci(1, 1, 100)], [Ci(91, 3, 100)], 0, "gamer.farm card swap #e0e0e0e0e0e0");
			var held = GamerFarm.Core.CardExchange.Held(mine, none);
			var kept = GamerFarm.Core.CardExchange.Verify(offer, recvMatch, held, _ => 5, 1, rules);
			var fine = GamerFarm.Core.CardExchange.Verify(offer, recvMatch, held, _ => 5, 1, GamerFarm.Core.CardExchange.Rules.From(new GamerFarm.Config.BotConfig()));
			Check("swaps: receiving, a swap that would give a card of a game it bought cards of is declined - with nothing bought, the same swap is accepted",
				kept.Verdict == GamerFarm.Core.CardExchange.Verdict.Decline && kept.Why.ToEnglish() == "it gives a card this account keeps"
				&& fine.Verdict == GamerFarm.Core.CardExchange.Verdict.Accept, $"{kept.Verdict} {fine.Verdict}");
			Check("swaps: the receiving side checks with what this account keeps", Src("src/GamerFarm/Modules/Trading.Swaps.cs").Split(", maxLoss, rules, now, leaving);").Length == 3);

			// Fair card swaps from anyone, the same.
			var fair = typeof(GamerFarm.Core.Bot).Assembly.GetType("GamerFarm.Modules.FairSwap")!.GetMethod("JudgeAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
			Type fairCard = fair.GetParameters()[2].ParameterType.GetGenericArguments()[0];
			var fairOffer = new GamerFarm.Core.TradeOffers.Offer(6, YouId, GamerFarm.Core.TradeOffers.Active, false, null, [Ci(1, 1, 100)], [Ci(91, 3, 100)]);
			object fairTask = fair.Invoke(null, [bb, fairOffer, Array.CreateInstance(fairCard, 0), CancellationToken.None])!;
			await (Task) fairTask;
			object fairResult = fairTask.GetType().GetProperty("Result")!.GetValue(fairTask)!;
			Check("fair card swaps: one giving a card of a game it bought cards of for a badge isn't fair - not before it's crafted",
				(bool?) fairResult.GetType().GetField("Item1")!.GetValue(fairResult) == false
				&& ((GamerFarm.Core.Said) fairResult.GetType().GetField("Item2")!.GetValue(fairResult)!).ToEnglish().Contains("bought for a badge", StringComparison.Ordinal));

			// Spare items: a game's cards it bought for a badge are kept, even copies that would be spare.
			GamerFarm.Core.SpareItem Card(ulong id, uint game) => new(id, game, GamerFarm.Core.SpareKind.Card, $"{game}-Scout", "Scout", true, true, 1, 2, 0);
			DateTime old = DateTime.UtcNow.AddDays(-30);
			GamerFarm.Core.SparePlan SparePlan(IReadOnlySet<uint> boughtGames) => GamerFarm.Core.Spare.Plan(new GamerFarm.Core.SpareInput {
				Items = [Card(1, 100), Card(2, 100), Card(3, 440), Card(4, 440)],
				Badges = new GamerFarm.Core.SpareBadges(new Dictionary<uint, int> { [100] = 5, [440] = 5 }, []),
				Rules = new GamerFarm.Core.SpareRules { On = true },
				Received = _ => old,
				Price = _ => new GamerFarm.Core.MarketPrice(10, DateTime.UtcNow.AddMinutes(-1), 10, 20),
				Sack = new GamerFarm.Core.MarketPrice(300, DateTime.UtcNow.AddMinutes(-1)),
				GemValue = _ => 40,
				BoughtGames = boughtGames
			});
			bool Acted(GamerFarm.Core.SparePlan p, ulong id) => p.Decisions.Single(d => d.Item.AssetId == id).Verdict is GamerFarm.Core.SpareVerdict.Gems or GamerFarm.Core.SpareVerdict.Sell;
			var withBuy = SparePlan(bought);
			Check("spare items: a spare copy of a card bought for a badge is kept until it's crafted, and says so; another game's spare copy still goes",
				!Acted(withBuy, 1) && !Acted(withBuy, 2) && Acted(withBuy, 3)
				&& withBuy.Decisions.Any(static d => d.Why.ToEnglish() == "bought for a badge - kept until it's crafted"));
			var noBuy = SparePlan(new HashSet<uint>());
			Check("spare items: with nothing bought, that game's spare copy goes", Acted(noBuy, 1) != Acted(noBuy, 2));
			Check("spare items: each look reads the games bought for a badge", Src("src/GamerFarm/Core/SpareRun.cs").Contains("BoughtGames = bought", StringComparison.Ordinal));

			// 'sell': with buying on, a set it's missing cards of keeps every level's copies (the missing ones will be bought).
			Check("sell: a set it's missing cards of keeps one copy each - with buying cards on, every copy the badge still needs; a finished badge none",
				(GamerFarm.Core.Seller.KeepCopies(4, wholeSet: false, buying: false) == 1) && (GamerFarm.Core.Seller.KeepCopies(4, wholeSet: false, buying: true) == 4)
				&& (GamerFarm.Core.Seller.KeepCopies(4, wholeSet: true, buying: false) == 4) && (GamerFarm.Core.Seller.KeepCopies(0, wholeSet: true, buying: true) == 0));
			Check("sell: a game it bought cards of for a badge isn't sold from", Src("src/GamerFarm/Core/Seller.cs").Contains("if (bought.Contains(game) || ((levelsLeft > 0) && (spare == 0))) {", StringComparison.Ordinal));

			// ── each its own daily limit ──
			var dl = NewBot("sw-daily");
			DateTime nowUtc = DateTime.UtcNow;
			var buyDay = GamerFarm.Modules.BuyLedger.Of(dl.Name);
			var swapDay = GamerFarm.Core.CardExchange.Ledger.Load(dl.Name);
			var spareDay = GamerFarm.Core.SpareLedger.Load(dl.Name);
			buyDay.Add(new GamerFarm.Modules.BuyLedger.Entry(nowUtc, 140, 1, 100, "100-Card 5"));
			Check("daily limits: money spent buying cards uses up no swaps and no spare items",
				swapDay.DoneToday(nowUtc) == 0 && spareDay.Fits(10, 1, 10, nowUtc.ToLocalTime()));
			swapDay.Counted(nowUtc, TimeSpan.Zero);
			swapDay.Counted(nowUtc, TimeSpan.Zero);
			spareDay.Count(50, nowUtc.ToLocalTime());
			Check("daily limits: swaps and spare items don't count as money spent buying cards, nor as each other",
				buyDay.SpentSince(nowUtc.AddDays(-1)) == 140 && swapDay.DoneToday(nowUtc) == 2 && spareDay.Fits(10, 2, 60, nowUtc.ToLocalTime()));
		} finally {
			foreach (var b in made) {
				await b.DisposeAsync();
			}

			GamerFarm.Core.CardExchange.Remember([]);
			GamerFarm.Core.CardExchange.Ledger.Reset();
			GamerFarm.Core.SparePrices.Reset();
			GamerFarm.Core.SpareLedger.ForgetLoaded();
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);

			TestTemp.Gone(root);   // tried again while a late write lets go (slow Macs)
		}
	}
}

/// <summary>A pretend web session for the card market: scripted answers to each kind of request, and a note of every request. Nothing reaches Steam.</summary>
sealed class FakeMarketWeb : GamerFarm.Core.IMarketWeb {
	/// <summary>createbuyorder's answers in turn (body, sent). Run out: no answer, sent.</summary>
	public Queue<(string? Body, bool Sent)> Orders { get; } = new();

	/// <summary>getbuyorderstatus's answers in turn. Run out: the last one again (null if none).</summary>
	public Queue<string?> Statuses { get; } = new();

	/// <summary>cancelbuyorder's answer.</summary>
	public string? CancelAnswer { get; set; } = "{\"success\":1}";

	/// <summary>After the cancel, getbuyorderstatus says this instead (null: carry on with <see cref="Statuses"/>).</summary>
	public string? AfterCancel { get; set; }

	public List<GamerFarm.Core.Confirmations.Item> Waiting { get; } = [];
	public bool AllowWorks { get; set; } = true;
	public bool DenyWorks { get; set; } = true;
	public bool CanConfirm { get; set; }
	public string SessionId => "fake";

	/// <summary>Every request, in order: "order:&lt;confirmation&gt;", "status:&lt;id&gt;", "cancel:&lt;id&gt;", "allow:&lt;id&gt;", "deny:&lt;id&gt;".</summary>
	public List<string> Calls { get; } = [];

	/// <summary>Every createbuyorder form, as it was sent.</summary>
	public List<Dictionary<string, string>> Forms { get; } = [];

	/// <summary>Done at each request, with its note - to cancel a token in the middle, say.</summary>
	public Action<string>? OnCall { get; set; }

	private string? _lastStatus;
	private bool _cancelled;

	private void Note(string call) {
		Calls.Add(call);
		OnCall?.Invoke(call);
	}

	public Task<string?> GetAsync(Uri url, CancellationToken ct) {
		ct.ThrowIfCancellationRequested();

		if (!url.AbsolutePath.Contains("getbuyorderstatus", StringComparison.Ordinal)) {
			return Task.FromResult<string?>(null);
		}

		string id = System.Web.HttpUtility.ParseQueryString(url.Query)["buy_orderid"] ?? "";
		Note("status:" + id);

		if (_cancelled && (AfterCancel != null)) {
			return Task.FromResult<string?>(AfterCancel);
		}

		if (Statuses.Count > 0) {
			_lastStatus = Statuses.Dequeue();
		}

		return Task.FromResult(_lastStatus);
	}

	public Task<(string? Body, bool Sent)> PostAsync(Uri url, Dictionary<string, string> form, Uri? referer, CancellationToken ct) {
		ct.ThrowIfCancellationRequested();

		if (url.AbsolutePath.Contains("cancelbuyorder", StringComparison.Ordinal)) {
			Note("cancel:" + form["buy_orderid"]);
			_cancelled = true;

			return Task.FromResult((CancelAnswer, true));
		}

		Note("order:" + form["confirmation"]);
		Forms.Add(new Dictionary<string, string>(form, StringComparer.Ordinal));

		return Task.FromResult(Orders.Count > 0 ? Orders.Dequeue() : ((string?) null, true));
	}

	public Task<(bool Ok, IReadOnlyList<GamerFarm.Core.Confirmations.Item> Items)> ConfirmationsAsync(CancellationToken ct) {
		ct.ThrowIfCancellationRequested();

		return Task.FromResult<(bool, IReadOnlyList<GamerFarm.Core.Confirmations.Item>)>((true, [.. Waiting]));
	}

	public Task<bool> ActAsync(GamerFarm.Core.Confirmations.Item item, bool accept, CancellationToken ct) {
		ct.ThrowIfCancellationRequested();
		Note((accept ? "allow:" : "deny:") + item.Id);
		bool ok = accept ? AllowWorks : DenyWorks;

		if (ok) {
			Waiting.Remove(item);
		}

		return Task.FromResult(ok);
	}

	public Task DelayAsync(TimeSpan wait, CancellationToken ct) => ct.IsCancellationRequested ? Task.FromCanceled(ct) : Task.CompletedTask;

	/// <summary>A confirmation waiting in the Steam app.</summary>
	public static GamerFarm.Core.Confirmations.Item Conf(ulong id, int type, ulong creator = 0) => new(id, 5, creator, type, "", "", [], "", 0);
}

/// <summary>The 1.8.2 checks that buying cards is safe when Steam is unclear. Fakes only - nothing reaches Steam.</summary>
static class BuySafetyChecks {
	public static async Task RunAsync(Action<string, bool, string> check, string repo) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
		string Src(string rel) => File.ReadAllText(Path.Combine(repo, rel)).Replace("\r\n", "\n");

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-buysafe-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		List<GamerFarm.Core.Bot> bots = [];

		GamerFarm.Core.Bot NewBot(GamerFarm.Config.BotConfig? cfg = null) {
			var b = new GamerFarm.Core.Bot("bs-" + Guid.NewGuid().ToString("N")[..8], cfg ?? new GamerFarm.Config.BotConfig { CraftBadges = true });
			bots.Add(b);
			return b;
		}

		const string Placed = "{\"success\":1,\"buy_orderid\":\"5001\"}";
		const string PlacedTrue = "{\"success\":true,\"buy_orderid\":5001}";
		const string Filled = "{\"success\":1,\"active\":0,\"purchased\":1,\"quantity\":\"1\",\"purchases\":[{\"price_total\":7}]}";
		const string Open = "{\"success\":1,\"active\":1,\"purchased\":0,\"quantity\":\"1\",\"purchases\":[]}";
		const string Closed = "{\"success\":1,\"active\":0,\"purchased\":0,\"quantity\":\"1\",\"purchases\":[]}";
		const string Confirm = "{\"success\":22,\"need_confirmation\":true,\"confirmation\":{\"confirmation_id\":\"900\"}}";

		async Task<(GamerFarm.Modules.BuyAnswer Answer, FakeMarketWeb Web, List<string> Noted)> Buy(Action<FakeMarketWeb> setup, CancellationToken ct = default) {
			var web = new FakeMarketWeb();
			setup(web);
			var market = new GamerFarm.Core.SteamCardMarket(NewBot(), web);
			List<string> noted = [];
			var answer = await market.BuyAsync(new GamerFarm.Modules.BuyOrder(730, "730-Card", 9, 0, new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 2)), noted.Add, ct);
			return (answer, web, noted);
		}

		try {
			// ── one purchase, start to end, against a pretend Steam ──
			var ok1 = await Buy(w => { w.Orders.Enqueue((Placed, true)); w.Statuses.Enqueue(Filled); });
			var ok2 = await Buy(w => { w.Orders.Enqueue((PlacedTrue, true)); w.Statuses.Enqueue(Filled); });
			Check("buy flow: placed (\"success\":1 or true), asked about, bought at what Steam says it paid - the order id noted first, nothing taken back",
				(ok1.Answer is { Result: GamerFarm.Modules.BuyResult.Bought, Paid: 7, Order: "5001" }) && ok1.Noted.SequenceEqual(["5001"]) && !ok1.Web.Calls.Any(static c => c.StartsWith("cancel", StringComparison.Ordinal))
				&& (ok2.Answer is { Result: GamerFarm.Modules.BuyResult.Bought, Paid: 7 }) && ok2.Noted.SequenceEqual(["5001"]),
				$"{ok1.Answer} {ok2.Answer} {string.Join(",", ok1.Web.Calls)}");
			Check("buy flow: any order id that isn't 0 means it went in, whatever \"success\" says",
				(GamerFarm.Core.SteamCardMarket.ReadOrder("{\"success\":16,\"buy_orderid\":\"77\"}").Kind == GamerFarm.Core.SteamCardMarket.OrderKind.Placed)
				&& (GamerFarm.Core.SteamCardMarket.ReadOrder("{\"success\":1,\"buy_orderid\":\"0\"}").Kind == GamerFarm.Core.SteamCardMarket.OrderKind.Unclear));

			var limited = await Buy(w => { w.Orders.Enqueue((Placed, true)); w.Statuses.Enqueue(null); });
			Check("buy flow: empty status answers (a rate limit) are never \"gone\" - taken back, counted as spent at its price, the order kept to ask again",
				(limited.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 9, Order: "5001" }) && limited.Web.Calls.Contains("cancel:5001"),
				$"{limited.Answer} {string.Join(",", limited.Web.Calls)}");
			var openThenGone = await Buy(w => { w.Orders.Enqueue((Placed, true)); w.Statuses.Enqueue(Open); w.AfterCancel = Closed; });
			Check("buy flow: still open (active 1) is never gone - taken back, and gone only once its status says active 0, purchased 0",
				(openThenGone.Answer.Result == GamerFarm.Modules.BuyResult.Gone) && (openThenGone.Web.Calls.Count(static c => c == "status:5001") >= 5) && openThenGone.Web.Calls.Contains("cancel:5001")
				&& (GamerFarm.Core.SteamCardMarket.ReadStatus(Open) is { Gone: false }) && (GamerFarm.Core.SteamCardMarket.ReadStatus(Closed) is { Gone: true })
				&& (GamerFarm.Core.SteamCardMarket.ReadStatus("{\"success\":1,\"purchased\":0}") is { Gone: false }),
				$"{openThenGone.Answer} {string.Join(",", openThenGone.Web.Calls)}");
			var cancelFails = await Buy(w => { w.Orders.Enqueue((Placed, true)); w.Statuses.Enqueue(Open); w.CancelAnswer = "{\"success\":false}"; });
			Check("buy flow: a cancel that fails leaves it unsure - counted as spent, never \"nothing bought\"",
				(cancelFails.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 9, Order: "5001" }) && cancelFails.Answer.Message.Contains("couldn't be taken back", StringComparison.Ordinal),
				$"{cancelFails.Answer}");
			var lateFill = await Buy(w => { w.Orders.Enqueue((Placed, true)); w.Statuses.Enqueue(Open); w.AfterCancel = Filled; });
			Check("buy flow: filled just as it was taken back - bought after all", lateFill.Answer is { Result: GamerFarm.Modules.BuyResult.Bought, Paid: 7 }, $"{lateFill.Answer}");

			var html = await Buy(w => w.Orders.Enqueue((null, true)));
			var htmlBody = await Buy(w => w.Orders.Enqueue(("<!DOCTYPE html><title>502 Bad Gateway</title>", true)));
			Check("buy flow: a 502/504 page (or no answer) to the order is unsure - counted at its price, not \"turned down\"",
				(html.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 9 }) && (htmlBody.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 9 }),
				$"{html.Answer} {htmlBody.Answer}");
			var refused = await Buy(w => w.Orders.Enqueue(("{\"success\":29,\"message\":\"You already have an active buy order for this item.\"}", true)));
			var refusedFalse = await Buy(w => w.Orders.Enqueue(("{\"success\":false,\"message\":\"no\"}", true)));
			var notSent = await Buy(w => w.Orders.Enqueue((null, false)));
			Check("buy flow: nothing happened only for Steam's readable no with no order, or a request that never left this PC",
				(refused.Answer is { Result: GamerFarm.Modules.BuyResult.Refused, Paid: 0 }) && refused.Answer.Message.Contains("active buy order", StringComparison.Ordinal)
				&& (refusedFalse.Answer.Result == GamerFarm.Modules.BuyResult.Refused) && (notSent.Answer is { Result: GamerFarm.Modules.BuyResult.NotSent, Paid: 0 }),
				$"{refused.Answer} {refusedFalse.Answer} {notSent.Answer}");
			var successNoId = await Buy(w => w.Orders.Enqueue(("{\"success\":1}", true)));
			var timedOut = await Buy(w => w.Orders.Enqueue(("{\"success\":16}", true)));
			Check("buy flow: \"success\" with no order id, or Steam's timed out, is unsure - not nothing",
				(successNoId.Answer.Result == GamerFarm.Modules.BuyResult.Unsure) && (timedOut.Answer.Result == GamerFarm.Modules.BuyResult.Unsure), $"{successNoId.Answer} {timedOut.Answer}");

			// Odd shapes never throw: unsure, and taken back when there's an order.
			var odd = await Buy(w => w.Orders.Enqueue(("{\"need_confirmation\":true,\"confirmation\":5}", true)));
			var oddStatus = await Buy(w => { w.Orders.Enqueue((Placed, true)); w.Statuses.Enqueue("{\"success\":1,\"active\":0,\"purchased\":1,\"purchases\":[1,\"x\",{\"price_subtotal\":\"5\",\"price_fee\":2}]}"); });
			Check("buy flow: answers of an odd shape don't throw - unclear is unsure, a status with odd purchases still reads",
				(odd.Answer.Result == GamerFarm.Modules.BuyResult.Unsure) && (oddStatus.Answer is { Result: GamerFarm.Modules.BuyResult.Bought, Paid: 7 })
				&& (GamerFarm.Core.SteamCardMarket.ReadOrder("[1,2]").Kind == GamerFarm.Core.SteamCardMarket.OrderKind.Unclear)
				&& (GamerFarm.Core.SteamCardMarket.ReadStatus("{\"success\":1,\"active\":0,\"purchased\":1,\"purchases\":{\"a\":1}}") is { Filled: true })
				&& (GamerFarm.Core.SteamCardMarket.ReadStatus("[]") == null),
				$"{odd.Answer} {oddStatus.Answer}");

			// ── Steam wanting the purchase confirmed ──
			// createbuyorder's "confirmation_id" (900 here) is the purchase confirmation's creator_id in the confirmation list -
			// not the list's own id, and not the buy order's id (live: 5794846816057392917 against order ids like 8715308020).
			// A trade with that number, a purchase whose own id is 900, or a purchase created by something else is never touched.
			Check("confirmation: only a market purchase whose creator id is the confirmation_id Steam named is it",
				GamerFarm.Core.SteamCardMarket.MatchPurchase(
					[FakeMarketWeb.Conf(900, GamerFarm.Core.Confirmations.Trade, creator: 900), FakeMarketWeb.Conf(900, 12, creator: 0), FakeMarketWeb.Conf(902, 12, creator: 999)], 900) == null
				&& GamerFarm.Core.SteamCardMarket.MatchPurchase([FakeMarketWeb.Conf(901, 12, creator: 900)], 900) is { Id: 901, CreatorId: 900 });
			var confirmed = await Buy(w => {
				w.CanConfirm = true;
				w.Waiting.Add(FakeMarketWeb.Conf(900, GamerFarm.Core.Confirmations.Trade));       // a trade with the same number: never touched
				w.Waiting.Add(FakeMarketWeb.Conf(900, 12, creator: 0));                             // the number only as its own id: not it
				w.Waiting.Add(FakeMarketWeb.Conf(902, 12, creator: 999));                           // a market purchase of something else
				w.Waiting.Add(FakeMarketWeb.Conf(901, 12, creator: 900));                           // the purchase: the number as its creator id
				w.Orders.Enqueue((Confirm, true));
				w.Orders.Enqueue((Placed, true));
				w.Statuses.Enqueue(Filled);
			});
			Check("confirmation: the market purchase created by that confirmation_id is accepted (by its own id), then the order goes in with the confirmation_id",
				(confirmed.Answer.Result == GamerFarm.Modules.BuyResult.Bought) && confirmed.Web.Calls.Take(3).SequenceEqual(["order:0", "allow:901", "order:900"])
				&& (confirmed.Web.Waiting.Count == 3) && confirmed.Web.Waiting.All(static i => (i.Type == GamerFarm.Core.Confirmations.Trade) || (i.Id != 901)),
				string.Join(",", confirmed.Web.Calls));
			var onlyTrade = await Buy(w => { w.CanConfirm = true; w.Waiting.Add(FakeMarketWeb.Conf(900, GamerFarm.Core.Confirmations.Trade)); w.Orders.Enqueue((Confirm, true)); });
			Check("confirmation: not found as a market purchase - nothing accepted or denied, and unsure (it may still be waiting in the Steam app)",
				(onlyTrade.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 9 }) && !onlyTrade.Web.Calls.Any(static c => c.StartsWith("allow", StringComparison.Ordinal) || c.StartsWith("deny", StringComparison.Ordinal)),
				$"{onlyTrade.Answer} {string.Join(",", onlyTrade.Web.Calls)}");
			var denied = await Buy(w => { w.CanConfirm = true; w.AllowWorks = false; w.Waiting.Add(FakeMarketWeb.Conf(901, 12, creator: 900)); w.Orders.Enqueue((Confirm, true)); });
			Check("confirmation: it couldn't be confirmed - exactly that one is denied, so nothing is left waiting, and nothing was bought",
				(denied.Answer is { Result: GamerFarm.Modules.BuyResult.Refused, Paid: 0 }) && denied.Web.Calls.SequenceEqual(["order:0", "allow:901", "deny:901"]),
				$"{denied.Answer} {string.Join(",", denied.Web.Calls)}");
			var stuck = await Buy(w => { w.CanConfirm = true; w.AllowWorks = false; w.DenyWorks = false; w.Waiting.Add(FakeMarketWeb.Conf(901, 12, creator: 900)); w.Orders.Enqueue((Confirm, true)); });
			Check("confirmation: couldn't confirm or deny - unsure, counted at its price", stuck.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 9 }, $"{stuck.Answer}");
			var confirmedUnclear = await Buy(w => { w.CanConfirm = true; w.Waiting.Add(FakeMarketWeb.Conf(901, 12, creator: 900)); w.Orders.Enqueue((Confirm, true)); w.Orders.Enqueue(("{\"success\":29,\"message\":\"x\"}", true)); });
			var confirmedSilent = await Buy(w => { w.CanConfirm = true; w.Waiting.Add(FakeMarketWeb.Conf(901, 12, creator: 900)); w.Orders.Enqueue((Confirm, true)); w.Orders.Enqueue((null, true)); });
			Check("confirmation: accepted, then anything without an order id is unsure - never 0 spent",
				(confirmedUnclear.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 9 }) && (confirmedSilent.Answer is { Result: GamerFarm.Modules.BuyResult.Unsure, Paid: 9 }),
				$"{confirmedUnclear.Answer} {confirmedSilent.Answer}");

			// ── a stop in the middle ──
			using (var cts = new CancellationTokenSource()) {
				var mid = await Buy(w => {
					w.Orders.Enqueue((Placed, true));
					w.Statuses.Enqueue(Open);
					w.AfterCancel = Closed;
					w.OnCall = c => { if (c.StartsWith("order", StringComparison.Ordinal)) { cts.Cancel(); } };
				}, cts.Token);
				Check("stop mid-purchase: once the order is sent it still asks, takes it back, and says how it ended - on its own clock",
					(mid.Answer.Result == GamerFarm.Modules.BuyResult.Gone) && mid.Web.Calls.Contains("cancel:5001") && mid.Web.Calls.Contains("status:5001"),
					$"{mid.Answer} {string.Join(",", mid.Web.Calls)}");
			}
			using (var cts = new CancellationTokenSource()) {
				cts.Cancel();
				var before = await Buy(w => w.Orders.Enqueue((Placed, true)), cts.Token);
				Check("stop before sending: nothing sent, nothing spent", (before.Answer.Result == GamerFarm.Modules.BuyResult.NotSent) && (before.Web.Calls.Count == 0), $"{before.Answer}");
			}

			// ── an earlier order asked about again ──
			var checkWeb = new FakeMarketWeb();
			checkWeb.Statuses.Enqueue(Open);
			checkWeb.AfterCancel = Closed;
			var checkAnswer = await new GamerFarm.Core.SteamCardMarket(NewBot(), checkWeb).CheckOrderAsync("6001", 9, "753-Card", CancellationToken.None);
			var checkFilledWeb = new FakeMarketWeb();
			checkFilledWeb.Statuses.Enqueue(Filled);
			var checkFilled = await new GamerFarm.Core.SteamCardMarket(NewBot(), checkFilledWeb).CheckOrderAsync("6002", 9, "753-Card", CancellationToken.None);
			Check("an earlier order: still open is taken back by its own id; filled is bought",
				(checkAnswer.Result == GamerFarm.Modules.BuyResult.Gone) && checkWeb.Calls.Contains("cancel:6001") && (checkFilled is { Result: GamerFarm.Modules.BuyResult.Bought, Paid: 7 }),
				$"{checkAnswer} {checkFilled} {string.Join(",", checkWeb.Calls)}");
			string marketSrc = Src("src/GamerFarm/Core/SteamCardMarket.cs");
			Check("an earlier order: only ids it placed - no listings page; a purchase confirmation is matched by its creator id",
				!marketSrc.Contains("mylistings", StringComparison.Ordinal) && marketSrc.Contains("(i.Type == MarketPurchase) && (i.CreatorId == creatorId)", StringComparison.Ordinal));

			// ── the module: written down before, set straight after ──
			FakeCardMarket Market() {
				var m = new FakeCardMarket();
				m.Sets[100] = new GamerFarm.Modules.CardSet(100, "Hundred", ["100-Card 1", "100-Card 2"], new Dictionary<string, int> { ["100-Card 1"] = 5, ["100-Card 2"] = 5 });
				m.Held[100] = new() { ["100-Card 1"] = 1 };
				m.Books["100-Card 1"] = FakeCardMarket.B(9);
				m.Books["100-Card 2"] = FakeCardMarket.B(9);
				return m;
			}
			GamerFarm.Modules.CardBuyer Buyer(GamerFarm.Core.Bot b, FakeCardMarket m, Func<CancellationToken, Task<DateTime>>? clock = null) {
				GamerFarm.Core.Switches.Set(b, GamerFarm.Core.Switches.Buy, true);
				return new GamerFarm.Modules.CardBuyer(b, m, GamerFarm.Modules.SwapCost.None, clock ?? FakeCardMarket.Clock);
			}

			var preBot = NewBot();
			var preMarket = Market();
			preMarket.OrderId = "7001";
			var preBuyer = Buyer(preBot, preMarket);
			List<GamerFarm.Modules.BuyLedger.Entry> during = [];
			preMarket.DuringBuy = () => during.AddRange(preBuyer.Ledger.All);
			var preResult = await preBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var preAfter = preBuyer.Ledger.All;
			Check("ledger: written down as pending at its price, with the order id, before the purchase answers - then set to what was paid",
				(during.Count == 1) && during[0] is { Pending: true, Cents: 9, Order: "7001" } && (preResult.Bought.Count == 1)
				&& (preAfter.Count == 1) && preAfter[0] is { Pending: false, Cents: 9, Order: "7001" },
				string.Join(" | ", during) + " / " + string.Join(" | ", preAfter));

			var throwBot = NewBot();
			var throwMarket = Market();
			throwMarket.OrderId = "7002";
			throwMarket.Throws = new OperationCanceledException();
			var throwBuyer = Buyer(throwBot, throwMarket);
			using (var cts = new CancellationTokenSource()) {
				throwMarket.DuringBuy = cts.Cancel;
				var throwResult = await throwBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, cts.Token);
				Check("stop mid-purchase: the spend is never lost - it stays counted, with its order to ask about, and nothing more is bought",
					throwBuyer.Ledger.All is [{ Pending: true, Cents: 9, Order: "7002" }] && (throwMarket.Bought.Count == 1) && (throwBuyer.Ledger.OpenOrders.Count == 1)
					&& throwResult.Problem.Contains("for sure", StringComparison.Ordinal),
					throwResult.Problem + " " + string.Join(" | ", throwBuyer.Ledger.All));
			}

			var refusedBot = NewBot();
			var refusedMarket = Market();
			refusedMarket.Answer = GamerFarm.Modules.BuyResult.Refused;
			var refusedResult = await Buyer(refusedBot, refusedMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var notSentBot = NewBot();
			var notSentMarket = Market();
			notSentMarket.Answer = GamerFarm.Modules.BuyResult.NotSent;
			var notSentResult = await Buyer(notSentBot, notSentMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("ledger: turned down or never sent - nothing counted; turned down waits for the usual look, never sent is tried again soon",
				(GamerFarm.Modules.BuyLedger.Of(refusedBot.Name).All.Count == 0) && refusedResult.Lasting
				&& (GamerFarm.Modules.BuyLedger.Of(notSentBot.Name).All.Count == 0) && !notSentResult.Lasting && (notSentResult.Problem.Length > 0),
				refusedResult.Problem + " / " + notSentResult.Problem);

			// The next look asks about orders that weren't settled - by the ids it wrote down, and no other.
			var sweepBot = NewBot();
			var sweepMarket = Market();
			var sweepLedger = GamerFarm.Modules.BuyLedger.Of(sweepBot.Name);
			DateTime t0 = DateTime.UtcNow.AddHours(-3);
			sweepLedger.Add(new(t0, 9, 20, 100, "100-Card 2", Pending: true, Order: "a1", Key: "k1"));
			sweepLedger.Add(new(t0, 9, 20, 100, "100-Card 2", Pending: true, Order: "b2", Key: "k2"));
			sweepLedger.Add(new(t0, 9, 20, 100, "100-Card 2", Pending: true, Order: "c3", Key: "k3"));
			sweepLedger.Add(new(t0, 9, 20, 100, "100-Card 2", Pending: true, Key: "k4"));
			sweepLedger.Add(new(t0, 9, 20, 100, "100-Card 1", Order: "d4", Key: "k5"));
			sweepMarket.Checks["a1"] = new(GamerFarm.Modules.BuyResult.Bought, 6, "", "a1");
			sweepMarket.Checks["b2"] = new(GamerFarm.Modules.BuyResult.Gone, 0, "", "b2");
			sweepMarket.Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 1);   // blocked: only the sweep runs
			await Buyer(sweepBot, sweepMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var swept = sweepLedger.All;
			Check("sweep: each look first asks about its own unsettled orders - bought (never counted under what it was counted at), gone off the list, still unsure stays counted",
				sweepMarket.Checked.SequenceEqual(["a1", "b2", "c3"])
				&& swept.Any(static e => e is { Key: "k1", Pending: false, Cents: 9 }) && !swept.Any(static e => e.Key == "k2")
				&& swept.Any(static e => e is { Key: "k3", Pending: true, Cents: 9 }) && swept.Any(static e => e is { Key: "k4", Pending: true })
				&& swept.Any(static e => e is { Key: "k5", Pending: false }),
				string.Join(",", sweepMarket.Checked) + " / " + string.Join(" | ", swept));
			Check("sweep: each order is asked about with its own card (Steam answers only from the card's page)",
				sweepMarket.CheckedHashes.SequenceEqual(["100-Card 2", "100-Card 2", "100-Card 2"]), string.Join(",", sweepMarket.CheckedHashes));

			// Asked for hours with no answer: not asked again. With nothing to prove it by, counted as bought at its price;
			// with what was held before, left to the inventory.
			var staleBot = NewBot();
			var staleMarket = Market();
			var staleLedger = GamerFarm.Modules.BuyLedger.Of(staleBot.Name);
			DateTime tOld = DateTime.UtcNow.AddHours(-7);
			staleLedger.Add(new(tOld, 4, 20, 100, "100-Card 2", Pending: true, Order: "s1", Key: "s1"));
			staleLedger.Add(new(tOld, 4, 20, 100, "100-Card 2", Pending: true, Order: "s2", Key: "s2", Before: []));
			staleLedger.Add(new(DateTime.UtcNow.AddHours(-5), 4, 20, 100, "100-Card 2", Pending: true, Order: "s3", Key: "s3"));
			staleMarket.Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 1);
			await Buyer(staleBot, staleMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var stale = staleLedger.All;
			Check("sweep: an order Steam left unsure for 6 hours is still asked about (and taken back) after the fresh ones, a few a look - it stays counted meanwhile",
				(staleMarket.Checked.FirstOrDefault() == "s3") && staleMarket.Checked.Order().SequenceEqual(["s1", "s2", "s3"])
				&& stale.Any(static e => e is { Key: "s1", Pending: true, Cents: 4 }) && stale.Any(static e => e is { Key: "s2", Pending: true, Cents: 4 })
				&& stale.Any(static e => e is { Key: "s3", Pending: true }),
				string.Join(",", staleMarket.Checked) + " / " + string.Join(" | ", stale));
			string buyerSrc = Src("src/GamerFarm/Modules/CardBuyer.cs");
			Check("sweep: with buying off, or outside its day, open orders are still asked about and taken back",
				buyerSrc.Contains("if (buying || (Ledger.OpenOrders.Count > 0) || (Ledger.OnPhone.Count > 0) || (Ledger.Unplaced.Count > 0)\n\t\t\t\t\t|| Ledger.All.Any(static e => e is { Pack: true, Pending: false, Opened: false })) {", StringComparison.Ordinal)
				&& buyerSrc.Contains("await SweepLockedAsync(ct, resume: false).ConfigureAwait(false);", StringComparison.Ordinal));

			// ── re-priced before a set is started ──
			var moveBot = NewBot();
			moveBot.Cfg.BuyMaxLevelPrice = 1f;   // the order, not the most to pay for a level
			var moveMarket = Market();
			moveMarket.Sets[200] = new GamerFarm.Modules.CardSet(200, "Two Hundred", ["200-Card 1", "200-Card 2"], new Dictionary<string, int> { ["200-Card 1"] = 5, ["200-Card 2"] = 5 });
			moveMarket.Held[200] = new() { ["200-Card 1"] = 1 };
			moveMarket.Books["200-Card 2"] = FakeCardMarket.B(4);
			moveMarket.AfterBookReads = (2, () => moveMarket.Books["100-Card 2"] = FakeCardMarket.B(15));
			var moveResult = await Buyer(moveBot, moveMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("whole sets: every card of a set is priced again before its first is bought - one that moved and the set isn't started, the next set still goes",
				moveMarket.Bought.Select(static b => b.Hash).SequenceEqual(["200-Card 2"]) && moveResult.Problem.Contains("moved since the plan", StringComparison.Ordinal),
				string.Join(",", moveMarket.Bought) + " " + moveResult.Problem);
			string appJs = Src("src/GamerFarm/wwwroot/app.js");
			Check("whole sets: the pop-up says what's true - only whole sets planned, the rest waits if a price moves partway",
				!appJs.Contains("never part of a set", StringComparison.Ordinal) && appJs.Contains("if one moves partway, the rest of the set waits for the next look", StringComparison.Ordinal));

			// ── foils and other things in a set ──
			System.Reflection.MethodInfo setCard = typeof(GamerFarm.Core.LevelPlanner).GetMethod("SetCard", BindingFlags.NonPublic | BindingFlags.Static)!;
			(string Hash, int Price, string Game)? SetCard(string json) {
				using var doc = System.Text.Json.JsonDocument.Parse(json);
				return ((string, int, string)?) setCard.Invoke(null, [doc.RootElement, 440u]);
			}
			var normal = SetCard("{\"hash_name\":\"440-Pyro\",\"sell_listings\":5,\"sell_price\":7,\"asset_description\":{\"type\":\"Team Fortress 2 Trading Card\"}}");
			Check("set: only the game's normal trading cards - never a foil, another game's card, or something without a card's type",
				(normal is ("440-Pyro", 7, "Team Fortress 2"))
				&& (SetCard("{\"hash_name\":\"440-Pyro (Foil)\",\"sell_listings\":5,\"sell_price\":70,\"asset_description\":{\"type\":\"Team Fortress 2 Foil Trading Card\"}}") == null)
				&& (SetCard("{\"hash_name\":\"570-Axe\",\"sell_listings\":5,\"sell_price\":7,\"asset_description\":{\"type\":\"Dota 2 Trading Card\"}}") == null)
				&& (SetCard("{\"hash_name\":\"440-Emoticon\",\"sell_listings\":5,\"sell_price\":7,\"asset_description\":{\"type\":\"Team Fortress 2 Emoticon\"}}") == null)
				&& (SetCard("{\"hash_name\":\"440-Spy\",\"sell_listings\":\"x\",\"sell_price\":7,\"asset_description\":{\"type\":\"Team Fortress 2 Trading Card\"}}") is ("440-Spy", 0, _))
				&& (SetCard("{\"hash_name\":\"440-Spy\"}") == null),
				$"{normal}");

			// ── the spending list can't be read, or saved ──
			var badBot = NewBot();
			string badFile = Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"buy-{badBot.Name}.json");
			Directory.CreateDirectory(Path.GetDirectoryName(badFile)!);
			File.WriteAllText(badFile, "{not json");
			var badMarket = Market();
			var badPlan = await GamerFarm.Modules.BuyPlan.MakeAsync(badBot.Cfg, badMarket, GamerFarm.Modules.SwapCost.None, GamerFarm.Modules.BuyLedger.Of(badBot.Name), badBot, DateTime.UtcNow, CancellationToken.None);
			GamerFarm.Core.Switches.Set(badBot, GamerFarm.Core.Switches.Buy, true);
			string badState = Commands.BuyingState(badBot);
			Check("unreadable list: said plainly - no made-up billions spent - nothing planned or bought, and the file is never written over",
				badPlan.Problem.Contains("can't be read", StringComparison.Ordinal) && badPlan.Lasting && (badPlan.DaySpent == 0) && (badMarket.Reads == 0)
				&& !GamerFarm.Core.SwitchPreview.Buy(badPlan, badBot.Cfg, true, badPlan.Problem).DaySpent.Contains(",", StringComparison.Ordinal)
				&& badState.Contains("can't be read", StringComparison.Ordinal) && !badState.Contains("today", StringComparison.Ordinal) && (File.ReadAllText(badFile) == "{not json")
				&& (GamerFarm.Modules.BuyLedger.Of(badBot.Name).SpentSince(DateTime.UtcNow.AddDays(-1)) > 1_000_000),
				badPlan.Problem + " / " + badState);
			var badResult = await new GamerFarm.Modules.CardBuyer(badBot, badMarket, GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("unreadable list: a look that would buy stops, said", (badMarket.Bought.Count == 0) && badResult.Lasting && badResult.Problem.Contains("can't be read", StringComparison.Ordinal), badResult.Problem);
			File.Delete(badFile);
			Check("unreadable list: deleted, it starts a fresh one", !GamerFarm.Modules.BuyLedger.Of(badBot.Name).Unreadable);

			var saveBot = NewBot();
			var saveMarket = Market();
			Directory.CreateDirectory(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", $"buy-{saveBot.Name}.json"));   // a folder where the file goes: it can't be saved
			var saveBuyer = Buyer(saveBot, saveMarket);
			var saveResult = await saveBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var saveAgain = await saveBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("list not saved: nothing is bought on it, and buying stops for the session, said",
				(saveMarket.Bought.Count == 0) && saveResult.Lasting && saveResult.Problem.Contains("couldn't be saved", StringComparison.Ordinal)
				&& saveAgain.Problem.Contains("couldn't be saved", StringComparison.Ordinal)
				&& buyerSrc.Contains("Log.Attention(new Said(\"card buying stopped · its spending list can't be read or saved\"), Bot.Name);", StringComparison.Ordinal),
				saveResult.Problem + " / " + saveAgain.Problem);

			// ── Steam's clock for the limits ──
			var clockBot = NewBot();
			var clockMarket = Market();
			GamerFarm.Modules.BuyLedger.Of(clockBot.Name).Add(new(DateTime.UtcNow.AddHours(-2), 145, 20, 1, "1-x"));
			DateTime steamNow = DateTime.UtcNow.AddDays(2);
			var clockResult = await Buyer(clockBot, clockMarket, _ => Task.FromResult(steamNow)).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("Steam's clock: the limits' windows and each purchase's time go by Steam's clock, not this PC's",
				(clockResult.Plan?.DaySpent == 0) && (clockMarket.Bought.Count == 1)
				&& GamerFarm.Modules.BuyLedger.Of(clockBot.Name).All.Any(e => (e.Card == "100-Card 2") && (e.At == steamNow)),
				$"{clockResult.Plan?.DaySpent} {clockResult.Problem}");
			Check("Steam's clock: the real module asks Steam's clock", buyerSrc.Contains("Confirmations.SteamTimeAsync(ct)", StringComparison.Ordinal) && buyerSrc.Contains("clock ?? SteamClockAsync", StringComparison.Ordinal));

			// ── switches, blocks and retries ──
			var unknownBot = NewBot();
			var unknownMarket = Market();
			unknownMarket.Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, -1);
			var unknownResult = await Buyer(unknownBot, unknownMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("wallet page didn't answer: how purchases are confirmed is unknown, so nothing is bought - and it asks again soon",
				(unknownMarket.Bought.Count == 0) && unknownResult.Problem.Contains("didn't say how", StringComparison.Ordinal) && !unknownResult.Lasting
				&& (unknownMarket.Reads == 0)
				&& (GamerFarm.Modules.BuyPlan.BlockOf(new(1, 20, false, 7)) == GamerFarm.Modules.BuyBlock.Unknown)
				&& (GamerFarm.Modules.BuyPlan.BlockOf(new(1, 20, false, 2)) == GamerFarm.Modules.BuyBlock.None)
				&& (GamerFarm.Modules.BuyPlan.BlockOf(new(1, 20, false, 0)) == GamerFarm.Modules.BuyBlock.None),
				unknownResult.Problem);
			var emailBot = NewBot();
			var emailMarket = Market();
			emailMarket.Wallet = new GamerFarm.Modules.CardMarket.Wallet(1000, 20, false, 1);
			var emailResult = await Buyer(emailBot, emailMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			var craftBot = NewBot(new GamerFarm.Config.BotConfig { CraftBadges = false });
			var craftMarket = Market();
			var craftResult = await Buyer(craftBot, craftMarket).LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("blocks: an email-confirm account or crafting off - nothing read from the market, and the next look waits for the usual time",
				emailResult.Lasting && (emailMarket.Reads == 0) && craftResult.Lasting && (craftMarket.Reads == 0) && (craftResult.Plan == null)
				&& buyerSrc.Contains("if ((result.Problem.Length > 0) && !result.Lasting) {", StringComparison.Ordinal),
				emailResult.Problem + " / " + craftResult.Problem);

			var pausedBot = NewBot();
			var pausedMarket = Market();
			var pausedBuyer = Buyer(pausedBot, pausedMarket);
			typeof(GamerFarm.Core.Bot).GetProperty("Paused")!.SetValue(pausedBot, true);
			var pausedResult = await pausedBuyer.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None);
			Check("pause: a paused account buys nothing, 'buy do' too",
				(pausedMarket.Bought.Count == 0) && pausedResult.Problem.Contains("paused", StringComparison.Ordinal)
				&& Src("src/GamerFarm/CommandsBuy.cs").Contains("if (bot.Paused) {", StringComparison.Ordinal), pausedResult.Problem);

			// ── one buyer per account ──
			var twoBot = NewBot();
			var twoMarket = Market();
			var first = Buyer(twoBot, twoMarket);
			var second = new GamerFarm.Modules.CardBuyer(twoBot, Market(), GamerFarm.Modules.SwapCost.None, FakeCardMarket.Clock);
			using var inBuy = new ManualResetEventSlim();
			using var letGo = new ManualResetEventSlim();
			twoMarket.DuringBuy = () => { inBuy.Set(); letGo.Wait(TimeSpan.FromSeconds(30)); };
			Task<GamerFarm.Modules.CardBuyer.Result> firstLook = Task.Run(() => first.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, CancellationToken.None));
			bool reached = inBuy.Wait(TimeSpan.FromSeconds(30));
			bool secondWaited;
			using (var soon = new CancellationTokenSource(TimeSpan.FromMilliseconds(300))) {
				try {
					await second.LookAsync(GamerFarm.Modules.CardBuyer.Mode.Now, soon.Token);
					secondWaited = false;
				} catch (OperationCanceledException) {
					secondWaited = true;
				}
			}
			letGo.Set();
			await firstLook;
			var notRunning = await second.BuyNowAsync();
			Check("one buyer: a second copy of the module (after a restore) waits for the first, and 'buy do' only runs on a running module",
				reached && secondWaited && notRunning.Problem.Contains("isn't running", StringComparison.Ordinal)
				&& Src("src/GamerFarm/CommandsBuy.cs").Contains("ScamWatch.AsYouAskedAsync(buyer.BuyNowAsync)", StringComparison.Ordinal),
				$"{reached} {secondWaited} {notRunning.Problem}");
		} finally {
			foreach (var b in bots) {
				await b.DisposeAsync();
			}

			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Modules.BuyLedger.ForgetLoaded();
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);

			TestTemp.Gone(root);   // tried again while a late write lets go (slow Macs)
		}
	}
}

/// <summary>
/// 1.8.2 card swaps can't be cheated: each attack a partner (or anybody talking to gamer.mom) could try, played against
/// the real code with a pretend Steam and a pretend gamer.mom. Fakes only.
/// </summary>
static class CardSwapCheatChecks {
	const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
	const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public;
	const ulong MeId = 76561198000000501UL, YouId = 76561198000000602UL, OtherId = 76561198000000703UL;

	static GamerFarm.Core.TradeOffers.Item Ci(ulong asset, ulong cls, string name, bool described = true) =>
		new(753, "6", asset, cls, 0, 1, "Team Fortress 2 Trading Card", name, 440, described, "", $"440-{name}");

	static GamerFarm.Core.InventoryContents Inv(params (ulong Asset, string Cls, string Name)[] cards) {
		var inv = new GamerFarm.Core.InventoryContents { Complete = true };
		foreach ((ulong asset, string cls, string name) in cards) {
			inv.Assets.Add(System.Text.Json.JsonDocument.Parse($"{{\"assetid\":\"{asset}\",\"classid\":\"{cls}\",\"instanceid\":\"0\",\"amount\":\"1\"}}").RootElement);
			inv.Descriptions[cls + "_0"] = System.Text.Json.JsonDocument.Parse($"{{\"classid\":\"{cls}\",\"instanceid\":\"0\",\"type\":\"Team Fortress 2 Trading Card\",\"name\":\"{name}\",\"market_hash_name\":\"440-{name}\",\"market_fee_app\":\"440\",\"tradable\":1,\"tags\":[{{\"category\":\"item_class\",\"internal_name\":\"item_class_2\"}}]}}").RootElement;
		}
		return inv;
	}

	static void Prices(Dictionary<string, int> cents) => GamerFarm.Core.SparePrices.Keep(new GamerFarm.Core.SparePrices.Game(440, 1, DateTime.UtcNow.Ticks,
		cents.ToDictionary(static c => c.Key, static c => new GamerFarm.Core.SparePrices.Row(c.Value, GamerFarm.Core.SpareKind.Card))));

	/// <summary>Sets a test seam by name - false when the code has no such seam.</summary>
	static bool Seam(object target, string name, object value) {
		PropertyInfo? p = target.GetType().GetProperty(name, Inst) ?? target.GetType().GetProperty(name, Stat);
		if (p == null) {
			return false;
		}
		p.SetValue(target, value);
		return true;
	}

	public static async Task RunAsync(Action<string, bool, string> check) {
		void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

		string realRoot = GamerFarm.Config.ConfigStore.Root;
		string root = Path.Combine(Path.GetTempPath(), "nf-swapcheat-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(root, "config"));
		GamerFarm.Config.ConfigStore.UseRoot(root);
		bool wasSuppressed = GamerFarm.Log.Suppressed;
		GamerFarm.Log.Suppressed = true;
		GamerFarm.Core.CardExchange.Ledger.Reset();
		List<GamerFarm.Core.Bot> made = [];

		GamerFarm.Core.Bot NewBot(string name, ulong steamId) {
			var bot = new GamerFarm.Core.Bot(name, new GamerFarm.Config.BotConfig());
			typeof(GamerFarm.Core.Bot).GetProperty("SteamId")!.SetValue(bot, steamId);
			typeof(GamerFarm.Core.Bot).GetProperty("WalletCurrency")!.SetValue(bot, SteamKit2.ECurrencyCode.USD);
			made.Add(bot);
			return bot;
		}

		try {
			// ── the sending side: what it confirms is the offer Steam made, priced by Steam's own names ──
			Prices(new() { ["440-Card10"] = 300, ["440-Gold"] = 300, ["440-Cheap"] = 3, ["440-Card50"] = 300 });
			var sBot = NewBot("swc-send", MeId);
			GamerFarm.Core.Switches.Set(sBot, GamerFarm.Core.Switches.Swaps, true);
			var sender = new GamerFarm.Modules.CardSwaps(sBot);
			var sInv = Inv((1, "10", "Card10"), (2, "10", "Card10"), (3, "10", "Card10"), (4, "10", "Card10"));
			var sent = new List<(ulong Id, List<GamerFarm.Core.Looting.Item> Give, List<GamerFarm.Core.Looting.Item> Take)>();
			var confirmed = new List<ulong>();
			var cancelled = new List<ulong>();
			Func<ulong, GamerFarm.Core.TradeOffers.Offer?> made1 = _ => null;
			bool dayOpen = true, scamHeld = false, confirmWorks = true;
			Seam(sender, "ReadInventory", (Func<CancellationToken, Task<GamerFarm.Core.InventoryContents?>>) (_ => Task.FromResult<GamerFarm.Core.InventoryContents?>(sInv)));
			Seam(sender, "ReadOffers", (Func<CancellationToken, Task<List<GamerFarm.Core.TradeOffers.Offer>?>>) (_ => Task.FromResult<List<GamerFarm.Core.TradeOffers.Offer>?>([])));
			Seam(sender, "ReadHold", (Func<ulong, string, CancellationToken, Task<TimeSpan?>>) ((_, _, _) => Task.FromResult<TimeSpan?>(TimeSpan.Zero)));
			Seam(sender, "Send", (Func<ulong, string, List<GamerFarm.Core.Looting.Item>, List<GamerFarm.Core.Looting.Item>, string, CancellationToken, Task<GamerFarm.Core.Looting.SwapSent>>) ((_, _, g, k, _, _) => {
				ulong id = 7000 + (ulong) sent.Count;
				sent.Add((id, g, k));
				return Task.FromResult(new GamerFarm.Core.Looting.SwapSent(true, id, true, "sent"));
			}));
			Seam(sender, "ReadOffer", (Func<ulong, CancellationToken, Task<(bool, GamerFarm.Core.TradeOffers.Offer?)>>) ((id, _) => Task.FromResult<(bool, GamerFarm.Core.TradeOffers.Offer?)>((true, made1(id)))));
			Seam(sender, "ConfirmOffer", (Func<ulong, CancellationToken, Task<bool>>) ((id, _) => { if (confirmWorks) confirmed.Add(id); return Task.FromResult(confirmWorks); }));
			Seam(sender, "Cancel", (Func<ulong, CancellationToken, Task<bool>>) ((id, _) => { cancelled.Add(id); return Task.FromResult(true); }));
			Seam(sender, "PriceCard", (Func<string, int, CancellationToken, Task>) ((_, _, _) => Task.CompletedTask));
			Seam(sender, "NameOf", (Func<ulong, CancellationToken, Task<string>>) ((_, _) => Task.FromResult("Partner")));
			Seam(sender, "DayOpen", (Func<bool>) (() => dayOpen));
			Seam(sender, "HeldByScamWatch", (Func<bool>) (() => scamHeld));
			MethodInfo look = typeof(GamerFarm.Modules.CardSwaps).GetMethod("LookAsync", Inst)!;
			async Task<string> Look(DateTime at) => ((GamerFarm.Core.Said) await (Task<GamerFarm.Core.Said>) look.Invoke(sender, [at, CancellationToken.None])!).ToEnglish();
			var sLedger = GamerFarm.Core.CardExchange.Ledger.Load(sBot.Name);
			DateTime t0 = DateTime.Today.AddHours(10).ToUniversalTime();
			GamerFarm.Core.TradeOffers.Offer Made(ulong id, int state, List<GamerFarm.Core.TradeOffers.Item> giving, List<GamerFarm.Core.TradeOffers.Item> receiving) =>
				new(id, YouId, state, true, null, giving, receiving, 0, "");

			// The partner listed its 3-cent card under a 3-dollar card's market name: paired for this account's 3-dollar card.
			var gold = new GamerFarm.Core.CardExchange.Match("b10000000001", t0, MeId, YouId, true, "Tok12345", [new(440, 10, "440-Card10", 1, 300, 40, "440-Gold", 901, 300)]);
			GamerFarm.Core.CardExchange.Remember([gold]);
			made1 = id => Made(id, GamerFarm.Core.TradeOffers.NeedsConfirmation, [Ci(1, 10, "Card10")], [Ci(901, 40, "Cheap")]);
			await Look(t0);
			Check("swap cheat: a 3-cent card listed under a 3-dollar card's name - the offer Steam made is priced by Steam's own names: never confirmed, taken back",
				(sent.Count == 1) && (confirmed.Count == 0) && cancelled.Contains(7000) && (sLedger.Of("b10000000001")?.State == "dropped") && !sLedger.IsBlocked(YouId),
				$"sent {sent.Count} confirmed {confirmed.Count} cancelled {string.Join(",", cancelled)} state {sLedger.Of("b10000000001")?.State}");

			// Steam left a description out of the offer it made: not a bad partner - asked again later, then confirmed.
			var blank = new GamerFarm.Core.CardExchange.Match("b10000000002", t0, MeId, YouId, true, "Tok12345", [new(440, 10, "440-Card10", 2, 300, 50, "440-Card50", 902, 300)]);
			GamerFarm.Core.CardExchange.Remember([blank]);
			sLedger.Change(l => l.NextAt = 0);
			bool described = false;
			made1 = id => Made(id, GamerFarm.Core.TradeOffers.NeedsConfirmation, [Ci(2, 10, "Card10")], [Ci(902, 50, "Card50", described)]);
			await Look(t0.AddMinutes(10));
			Check("swap cheat: Steam didn't describe a card in the offer it made - not taken back, the partner not blocked, nothing confirmed yet",
				(sent.Count == 2) && !cancelled.Contains(7001) && !sLedger.IsBlocked(YouId) && (confirmed.Count == 0) && (sLedger.Of("b10000000002")?.State == "sent"),
				$"cancelled {string.Join(",", cancelled)} blocked {sLedger.IsBlocked(YouId)} state {sLedger.Of("b10000000002")?.State}");
			described = true;
			await Look(t0.AddMinutes(50));
			Check("swap cheat: ...and once Steam says what it is, it's checked and confirmed", confirmed.SequenceEqual([7001UL]), string.Join(",", confirmed));

			// Its offer waits on the authenticator: outside its day, or held by scam watch, it's never confirmed.
			var later = new GamerFarm.Core.CardExchange.Match("b10000000003", t0, MeId, YouId, true, "Tok12345", [new(440, 10, "440-Card10", 3, 300, 50, "440-Card50", 903, 300)]);
			GamerFarm.Core.CardExchange.Remember([later]);
			sLedger.Change(l => l.NextAt = 0);
			confirmWorks = false;
			made1 = id => Made(id, GamerFarm.Core.TradeOffers.NeedsConfirmation, [Ci(3, 10, "Card10")], [Ci(903, 50, "Card50")]);
			await Look(t0.AddMinutes(60));
			confirmWorks = true;
			dayOpen = false;
			await Look(t0.AddMinutes(100));
			Check("swap cheat: an offer waiting on its confirmation isn't confirmed outside the account's day", (sent.Count == 3) && !confirmed.Contains(7002), string.Join(",", confirmed));
			dayOpen = true;
			scamHeld = true;
			await Look(t0.AddMinutes(140));
			Check("swap cheat: ...nor while scam watch holds its trades", !confirmed.Contains(7002), string.Join(",", confirmed));
			scamHeld = false;
			await Look(t0.AddMinutes(180));
			Check("swap cheat: ...and is, once it's its day and nothing holds it", confirmed.Contains(7002), string.Join(",", confirmed));

			// Swaps turned off: its own offers still out are taken back.
			made1 = id => Made(id, GamerFarm.Core.TradeOffers.Active, [Ci(3, 10, "Card10")], [Ci(903, 50, "Card50")]);
			GamerFarm.Core.Switches.Set(sBot, GamerFarm.Core.Switches.Swaps, false);
			await Look(t0.AddMinutes(220));
			Check("swap cheat: swaps turned off - its swap offers still out are taken back", cancelled.Contains(7002) && (sLedger.Of("b10000000003")?.State == "dropped"),
				$"cancelled {string.Join(",", cancelled)} state {sLedger.Of("b10000000003")?.State}");

			// ── the receiving side: a match used once, an old one, keep counts, copies promised elsewhere ──
			Prices(new() { ["440-Card10"] = 5, ["440-Card40"] = 6 });
			var rBot = NewBot("swc-recv", MeId);
			GamerFarm.Core.Switches.Set(rBot, GamerFarm.Core.Switches.Swaps, true);
			var trades = new GamerFarm.Modules.Trading(rBot);
			var rInv = Inv((1, "10", "Card10"), (2, "10", "Card10"), (3, "10", "Card10"));
			var live = new List<GamerFarm.Core.TradeOffers.Offer>();
			Seam(trades, "ReadCards", (Func<CancellationToken, Task<GamerFarm.Core.InventoryContents?>>) (_ => Task.FromResult<GamerFarm.Core.InventoryContents?>(rInv)));
			Seam(trades, "PriceCard", (Func<string, int, CancellationToken, Task>) ((_, _, _) => Task.CompletedTask));
			Seam(trades, "ReadOffers", (Func<CancellationToken, Task<List<GamerFarm.Core.TradeOffers.Offer>?>>) (_ => Task.FromResult<List<GamerFarm.Core.TradeOffers.Offer>?>([.. live])));
			MethodInfo judge = typeof(GamerFarm.Modules.Trading).GetMethod("ExchangeJudgeNowAsync", Inst)!;
			async Task<bool?> Judge(ulong id, string match, ulong asset) {
				var offer = new GamerFarm.Core.TradeOffers.Offer(id, YouId, GamerFarm.Core.TradeOffers.Active, false, null, [Ci(asset, 10, "Card10")], [Ci(901, 40, "Card40")], 0, "gamer.farm card swap #" + match);
				live.Add(offer);
				try {
					object task = judge.Invoke(trades, [offer, CancellationToken.None])!;
					await (Task) task;
					object result = task.GetType().GetProperty("Result")!.GetValue(task)!;
					return (bool?) result.GetType().GetField("Item1")!.GetValue(result);
				} finally {
					live.Remove(offer);
				}
			}
			GamerFarm.Core.CardExchange.Match Recv(string id, DateTime when, ulong asset = 1) =>
				new(id, when, MeId, YouId, false, "", [new(440, 10, "440-Card10", asset, 5, 40, "440-Card40", 901, 6)]);
			var rLedger = GamerFarm.Core.CardExchange.Ledger.Load(rBot.Name);
			DateTime now = DateTime.UtcNow;
			GamerFarm.Core.CardExchange.Remember([Recv("c00000000001", now)]);
			Check("swap cheat: a fair offer for a fresh match is accepted (the checks below are what changes)", await Judge(80, "c00000000001", 1) == true);
			rLedger.SetState("c00000000001", "done", YouId, now, 79);
			Check("swap cheat: the same offer sent again for a match that's done is never accepted", await Judge(81, "c00000000001", 2) == false);
			GamerFarm.Core.CardExchange.Remember([Recv("c00000000002", now.AddDays(-3))]);
			Check("swap cheat: an offer for a match paired 3 days ago is never accepted", await Judge(82, "c00000000002", 1) == false);
			rBot.Cfg.SpareKeepCopies = 3;
			GamerFarm.Core.CardExchange.Remember([Recv("c00000000003", now)]);
			Check("swap cheat: \"Keep this many of each card\" 3, 3 held - giving one would leave 2: never accepted", await Judge(83, "c00000000003", 1) == false);
			rBot.Cfg.SpareKeepCopies = 1;
			rInv = Inv((1, "10", "Card10"), (2, "10", "Card10"));
			GamerFarm.Core.CardExchange.Remember([Recv("c00000000004", now), Recv("c00000000008", now),
				Recv("c00000000005", now, asset: 1) with { Pairs = [new(440, 10, "440-Card10", 1, 5, 50, "440-Card50", 905, 6)] }]);
			Check("swap cheat: the copy it asks for is promised to another open match - never accepted", await Judge(84, "c00000000004", 1) == false);
			Check("swap cheat: another copy, but 2 held and 1 promised elsewhere - giving it would be the last: never accepted", await Judge(85, "c00000000008", 2) == false);
			rInv = Inv((1, "10", "Card10"), (2, "10", "Card10"), (3, "10", "Card10"));
			GamerFarm.Core.CardExchange.Remember([Recv("c00000000006", now), Recv("c00000000007", now)]);
			live.Add(new GamerFarm.Core.TradeOffers.Offer(999, OtherId, GamerFarm.Core.TradeOffers.Active, true, null, [Ci(3, 10, "Card10")], [], 0, ""));
			Check("swap cheat: the copy it asks for is already on another offer - never accepted", await Judge(86, "c00000000006", 3) == false);
			live.Clear();
			Check("swap cheat: the same with nothing else going on is accepted", await Judge(87, "c00000000007", 3) == true);

			// ── what a missing card costs by a swap: only by Steam's own name for it, from this account's side ──
			var cBot = NewBot("swc-cost", MeId);
			GamerFarm.Core.Switches.Set(cBot, GamerFarm.Core.Switches.Swaps, true);
			var lie = new GamerFarm.Core.CardExchange.Match("c0c0c0c0c0c1", DateTime.UtcNow, MeId, YouId, true, "Tok12345", [new(100, 1, "100-Card 1", 11, 3, 5, "100-Card 5", 99, 9)]);
			GamerFarm.Core.CardExchange.Remember([lie]);
			long? Cost(string hash) => GamerFarm.Core.CardExchange.CostOf(cBot, 100, hash, DateTime.UtcNow);
			Check("swap cheat: a card a partner only SAYS it will give (gamer.mom's name for it) doesn't hold buying back", Cost("100-Card 5") == null, $"{Cost("100-Card 5")}");
			var cLedger = GamerFarm.Core.CardExchange.Ledger.Load(cBot.Name);
			cLedger.SetState(lie.Id, "sent", YouId, DateTime.UtcNow, 555);
			Check("swap cheat: an offer out that hasn't been checked yet doesn't either", Cost("100-Card 5") == null, $"{Cost("100-Card 5")}");
			PropertyInfo? gets = typeof(GamerFarm.Core.CardExchange.Record).GetProperty("Gets");
			gets?.SetValue(cLedger.Of(lie.Id), new List<string> { "100-Card 4" });
			Check("swap cheat: an offer out, checked, bringing another card - that card isn't waited for", (gets != null) && (Cost("100-Card 5") == null) && (Cost("100-Card 4") == 0));

			// ── what gamer.mom hands over: names of the pair's own game, trade tokens of Steam's own shape ──
			string Reply(string tok, string give, string get) => "{\"m\":[{\"id\":\"a1b2c3d4e5f6\",\"t\":1760000000000,\"me\":\"76561198000000501\",\"you\":\"76561198000000602\",\"send\":true,\"tok\":\"" + tok
				+ "\",\"p\":[[440,\"10\",\"" + give + "\",\"101\",5,\"30\",\"" + get + "\",\"901\",6]]}],\"up\":true,\"wait\":0}";
			Check("swap cheat: a pair with a card named for another game is never taken - the whole match is skipped",
				GamerFarm.Core.CardExchange.ParseReply(Reply("Tok12345", "440-Scout", "440-Pyro"))!.Matches.Count == 1
				&& GamerFarm.Core.CardExchange.ParseReply(Reply("Tok12345", "440-Scout", "730-AK-47"))!.Matches.Count == 0
				&& GamerFarm.Core.CardExchange.ParseReply(Reply("Tok12345", "Scout", "440-Pyro"))!.Matches.Count == 0);
			Check("swap cheat: a trade token that isn't Steam's shape is never used - the match is skipped",
				GamerFarm.Core.CardExchange.ParseReply(Reply("Tok 1234", "440-Scout", "440-Pyro"))!.Matches.Count == 0
				&& GamerFarm.Core.CardExchange.ParseReply(Reply("Tok12345\\\"}", "440-Scout", "440-Pyro"))!.Matches.Count == 0
				&& GamerFarm.Core.CardExchange.ParseReply(Reply("ab", "440-Scout", "440-Pyro"))!.Matches.Count == 0);
			MethodInfo sendSwap = typeof(GamerFarm.Core.Looting).GetMethod("SendCardSwapAsync", Stat)!;
			var oneCard = new List<GamerFarm.Core.Looting.Item> { new(1, 10, 0, 1, "", "440-Card10", 753, 6, 440) };
			var refused = await (Task<GamerFarm.Core.Looting.SwapSent>) sendSwap.Invoke(null, [cBot, YouId, "Tok\",\"x", oneCard, oneCard, "note", CancellationToken.None])!;
			Check("swap cheat: sending, a trade token that isn't Steam's shape is refused before anything is built", !refused.Ok && refused.Message.Contains("trade link", StringComparison.Ordinal), refused.Message);

			// ── a stranger's swap whose trade hold Steam won't say: left for you, and the log says why ──
			var hBot = NewBot("swc-hold", MeId);
			var hTrades = new GamerFarm.Modules.Trading(hBot);
			bool seamed = Seam(hTrades, "ReadHold", (Func<ulong, string, CancellationToken, Task<TimeSpan?>>) ((_, _, _) => Task.FromResult<TimeSpan?>(null)));
			MethodInfo? holdVerdict = typeof(GamerFarm.Modules.Trading).GetMethod("HoldVerdictAsync", Inst);
			var stranger = new GamerFarm.Core.TradeOffers.Offer(4242, OtherId, GamerFarm.Core.TradeOffers.Active, false, null, [Ci(1, 10, "Card10")], [Ci(901, 40, "Card40")]);
			long mark = GamerFarm.Log.Recent(1).LastOrDefault()?.Seq ?? 0;
			var answers = new List<bool?>();
			for (int i = 0; (holdVerdict != null) && (i < 3); i++) {
				answers.Add(await (Task<bool?>) holdVerdict.Invoke(hTrades, [stranger, false, CancellationToken.None])!);
			}
			var heldSwaps = (HashSet<ulong>) typeof(GamerFarm.Modules.Trading).GetField("_heldSwaps", Inst)!.GetValue(hTrades)!;
			Check("swap cheat: Steam won't say whether a stranger's swap would be held - asked twice more, then left for you, never accepted on a guess",
				seamed && (answers.Count == 3) && (answers[0] == null) && (answers[1] == null) && (answers[2] == false) && heldSwaps.Contains(4242), string.Join(",", answers));
			Check("swap cheat: ...and the log says why",
				GamerFarm.Log.Since(mark).Any(e => e.Said.ToEnglish().Contains("Steam won't say whether it would be held", StringComparison.Ordinal)),
				string.Join(" | ", GamerFarm.Log.Since(mark).Select(e => e.Said.ToEnglish())));

			// ── talking to gamer.mom: proving each account, and taking an opted-out one off at once ──
			File.Delete(Path.Combine(GamerFarm.Config.ConfigStore.ConfigDir, "state", "cardswaps.json"));
			var site = new FakeSwapSite();
			using var http = new HttpClient(site);
			var y = NewBot("swc-y", MeId);
			var z = NewBot("swc-z", OtherId);
			GamerFarm.Core.Switches.Set(y, GamerFarm.Core.Switches.Swaps, true);
			GamerFarm.Core.Switches.Set(z, GamerFarm.Core.Switches.Swaps, true);
			bool zReadable = true;
			Func<GamerFarm.Core.Bot, CancellationToken, Task<System.Text.Json.Nodes.JsonObject?>> build = (b, _) => Task.FromResult<System.Text.Json.Nodes.JsonObject?>(
				(b == z) && !zReadable ? null : GamerFarm.Core.CardExchange.AccountJson(b.SteamId, "Tok12345", 1, true, 0, false, [], []));
			bool proving = typeof(GamerFarm.Core.CardExchange).GetProperty("ProveSeam", Stat) is { } proveSeam
				&& SetStatic(proveSeam, (Func<GamerFarm.Core.Bot, CancellationToken, Task<string?>>) ((b, _) => Task.FromResult<string?>("openid.mode=id_res&who=" + b.SteamId)));
			List<GamerFarm.Core.Bot> both = [y, z];
			DateTime y0 = DateTime.UtcNow;
			site.Reply = "{\"m\":[],\"up\":true,\"wait\":0,\"pv\":[\"" + MeId + "\"]}";
			await GamerFarm.Core.CardExchange.SyncAsync(http, both, build, y0, CancellationToken.None);
			var acc1 = System.Text.Json.Nodes.JsonNode.Parse(site.Bodies[^1])!["acc"]!.AsArray();
			Check("swap cheat: each account goes with its proof of being signed in (Steam's own answer) - gamer.mom pairs nothing else",
				proving && (acc1.Count == 2) && acc1.All(a => a!["pf"]?.ToString() == "openid.mode=id_res&who=" + a["s"]!.ToString()), site.Bodies[^1]);
			await GamerFarm.Core.CardExchange.SyncAsync(http, both, build, y0.AddHours(14), CancellationToken.None);
			var acc2 = System.Text.Json.Nodes.JsonNode.Parse(site.Bodies[^1])!["acc"]?.AsArray();
			Check("swap cheat: an account gamer.mom says is proven isn't proven again; one it doesn't, is",
				(acc2 != null) && (acc2.Single(a => a!["s"]!.ToString() == MeId.ToString())!["pf"] == null) && (acc2.Single(a => a!["s"]!.ToString() == OtherId.ToString())!["pf"] != null), site.Bodies[^1]);
			GamerFarm.Core.Switches.Set(y, GamerFarm.Core.Switches.Swaps, false);
			zReadable = false;
			site.Reply = "{\"m\":[],\"up\":false,\"wait\":0,\"rm\":true}";
			int before = site.Bodies.Count;
			await GamerFarm.Core.CardExchange.SyncAsync(http, both, build, y0.AddHours(15), CancellationToken.None);
			string rmBody = site.Bodies.Count > before ? site.Bodies[^1] : "";
			Check("swap cheat: an account turned off while the other's cards can't be read - it still comes off gamer.mom at once",
				rmBody.Contains("\"rm\":[\"" + MeId + "\"]", StringComparison.Ordinal) && !rmBody.Contains(OtherId + "\",\"t\"", StringComparison.Ordinal), rmBody);
			await GamerFarm.Core.CardExchange.SyncAsync(http, both, build, y0.AddHours(16), CancellationToken.None);
			Check("swap cheat: ...and once gamer.mom took it off, it isn't asked again", !site.Bodies[^1].Contains("\"rm\"", StringComparison.Ordinal), site.Bodies[^1]);

			// ── signing in to gamer.mom through Steam: Steam's own form, Steam's own answer, for this account only ──
			MethodInfo? proofFrom = typeof(GamerFarm.Core.CardExchange).GetMethod("ProofFromAsync", Stat);
			MethodInfo? hashOf = typeof(GamerFarm.Core.CardExchange).GetMethod("InstallHash", Stat);
			string expectHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("nocat.farm swaps 0123456789abcdef0123456789abcdef")))[..16];
			Check("swap cheat: the install's number goes to Steam only as its hash - the same one gamer.mom works out",
				(hashOf != null) && ((string) hashOf.Invoke(null, ["0123456789abcdef0123456789abcdef"])! == expectHash));
			string page = "<html><form name=\"loginForm\" id=\"openidForm\" action=\"https://steamcommunity.com/openid/login\" method=\"POST\">"
				+ "<input type=\"hidden\" name=\"action\" value=\"steam_openid_login\"><input type=\"hidden\" name=\"openid.mode\" value=\"checkid_setup\">"
				+ "<input type=\"hidden\" name=\"openidparams\" value=\"abc&amp;def\"><input type=\"hidden\" name=\"nonce\" value=\"n0nce\"><input type=\"image\" id=\"imageLogin\"></form></html>";
			Uri? asked = null;
			List<KeyValuePair<string, string>>? posted = null;
			string back = "https://gamer.mom/api/farm/swap/proof?i=" + expectHash + "&t=1&openid.ns=http%3A%2F%2Fspecs.openid.net%2Fauth%2F2.0&openid.mode=id_res"
				+ "&openid.claimed_id=https%3A%2F%2Fsteamcommunity.com%2Fopenid%2Fid%2F" + MeId + "&openid.sig=x";
			async Task<string?> Prove(string html, string location, ulong who) {
				if (proofFrom == null) {
					return "no such method";
				}
				Func<Uri, CancellationToken, Task<string?>> get = (u, _) => { asked = u; return Task.FromResult<string?>(html); };
				Func<Uri, IReadOnlyList<KeyValuePair<string, string>>, Uri, CancellationToken, Task<GamerFarm.Core.WebSession.Redirected>> post =
					(_, f, _, _) => { posted = [.. f]; return Task.FromResult(new GamerFarm.Core.WebSession.Redirected(new Uri(location), 302, null)); };
				return (await (Task<GamerFarm.Core.CardExchange.Proved>) proofFrom.Invoke(null, [get, post, who, expectHash, new DateTime(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc), CancellationToken.None])!).Query;
			}
			string? proof = await Prove(page, back, MeId);
			Check("swap cheat: signing in posts back Steam's own form and hands gamer.mom Steam's answer as it came",
				(proof == back[(back.IndexOf('?') + 1)..]) && (posted != null) && posted.Any(f => f is { Key: "openidparams", Value: "abc&def" }) && posted.Any(f => f is { Key: "nonce", Value: "n0nce" })
				&& (asked != null) && Uri.UnescapeDataString(asked.Query).Contains("openid.return_to=https://gamer.mom/api/farm/swap/proof?i=" + expectHash + "&t=", StringComparison.Ordinal)
				&& Uri.UnescapeDataString(asked.Query).Contains("openid.realm=https://gamer.mom/", StringComparison.Ordinal), $"{proof} | {asked}");
			Check("swap cheat: not signed in (Steam's login page), an answer for another account, or one sent elsewhere - no proof",
				(proofFrom != null) && (await Prove("<html>Sign in</html>", back, MeId) == null) && (await Prove(page, back, OtherId) == null)
				&& (await Prove(page, back.Replace("https://gamer.mom/", "https://evil.example/", StringComparison.Ordinal), MeId) == null)
				&& (await Prove(page, back.Replace("https://gamer.mom/", "https://nocat.lol/", StringComparison.Ordinal), MeId) == null));
		} finally {
			foreach (var bot in made) {
				await bot.DisposeAsync();
			}
			typeof(GamerFarm.Core.CardExchange).GetProperty("ProveSeam", Stat)?.SetValue(null, null);
			GamerFarm.Core.CardExchange.Remember([]);
			GamerFarm.Core.CardExchange.Ledger.Reset();
			GamerFarm.Core.SparePrices.Reset();
			GamerFarm.Log.Suppressed = wasSuppressed;
			GamerFarm.Config.ConfigStore.UseRoot(realRoot);
			try {
				Directory.Delete(root, true);
			} catch {
				// the temp folder empties itself eventually
			}
		}
	}

	static bool SetStatic(PropertyInfo p, object value) {
		p.SetValue(null, value);
		return true;
	}
}
