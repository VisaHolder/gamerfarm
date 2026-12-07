using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using GamerFarm.Config;
using GamerFarm.Core;

namespace GamerFarm.Plugins;

/// <summary>
/// 2.1.3 (from PR #12): whether an add-on can send trade offers by itself, read from its file before it runs - and the
/// owner's yes to that, kept against the file's SHA-256.
/// </summary>
/// <remarks>
/// A plugin sends a trade offer the one way the host gives it: a 'sendswap' line through
/// <see cref="IPluginHost.RunCommandAsync"/>. The host interface has no other method that sends one (a trade judge only
/// answers offers somebody else sent, under its own switches). So the scan looks for that command in the strings the file
/// carries (the #US heap every string literal in its code is kept in), with System.Reflection.Metadata, without loading it.
/// The plugin API has no field where an add-on says what it does, so the file is the only source.
///
/// A file that builds the word at run time gets past the scan, not past the gate: a card swap from a human-mode account
/// goes out only for an add-on whose file the owner said yes to (<see cref="GamerFarm.Commands.SendSwapRefused"/>).
/// </remarks>
public static class TradeScan {
	/// <summary>The commands that send a trade offer to somebody else for an add-on.</summary>
	internal static readonly string[] TradeCommands = ["sendswap"];

	/// <summary>The words the owner is asked, in the dashboard's box and the log.</summary>
	internal const string WarningText =
		"{0} can send trade offers from your accounts by itself, including accounts in human mode, which makes them act less like a person and can put them at risk. Enable it anyway?";

	/// <summary>The question for one add-on.</summary>
	public static Said Warning(string addon) => new(WarningText, addon);

	/// <summary>Whether a reply is that question (the install and the switch on the Plugins page ask it).</summary>
	public static bool IsWarning(Said said) => said.English == WarningText;

	/// <summary>A file's SHA-256, lowercase hex.</summary>
	public static string Hash(byte[] image) => Convert.ToHexStringLower(SHA256.HashData(image));

	/// <summary>Whether this file's code names a command that sends a trade offer. Not a .NET file: false (it won't load either).</summary>
	public static bool CanSendTrades(byte[] image) {
		try {
			using PEReader pe = new(ImmutableArray.Create(image));

			if (!pe.HasMetadata) {
				return false;
			}

			MetadataReader md = pe.GetMetadataReader();

			if (md.GetHeapSize(HeapIndex.UserString) <= 1) {
				return false;
			}

			for (UserStringHandle h = MetadataTokens.UserStringHandle(1); !h.IsNil; h = md.GetNextHandle(h)) {
				string s = md.GetUserString(h);

				if (TradeCommands.Any(c => s.Contains(c, StringComparison.OrdinalIgnoreCase))) {
					return true;
				}
			}

			return false;
		} catch (Exception e) when (e is BadImageFormatException or InvalidOperationException or ArgumentException) {
			return false;
		}
	}

	/// <summary>The file on disk: whether it can send trades, and its hash. Unreadable: (false, "").</summary>
	public static (bool CanTrade, string Hash) OfFile(string path) {
		try {
			byte[] image = File.ReadAllBytes(path);

			return (CanSendTrades(image), Hash(image));
		} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
			return (false, "");
		}
	}

	/// <summary>Whether the owner said yes to this exact file.</summary>
	public static bool Confirmed(string hash) =>
		(hash.Length > 0) && Live.Global.TradingAddonsConfirmed.Contains(hash, StringComparer.OrdinalIgnoreCase);

	/// <summary>The owner's yes to this file, saved with the global settings, and said in the log.</summary>
	public static void Confirm(string addon, string hash) {
		if (hash.Length == 0) {
			return;
		}

		lock (ConfigStore.GlobalEditGate) {
			if (!Live.Global.TradingAddonsConfirmed.Contains(hash, StringComparer.OrdinalIgnoreCase)) {
				Live.Global.TradingAddonsConfirmed = [.. Live.Global.TradingAddonsConfirmed, hash.ToLowerInvariant()];
				ConfigStore.SaveGlobal(Live.Global);
			}
		}

		Log.Warn(new Said("add-on {0} may send trade offers by itself now, from human-mode accounts too - you said yes", addon));
	}
}
