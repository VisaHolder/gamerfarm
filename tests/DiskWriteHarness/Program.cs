// 2.1.0: see PricingRun. 2.1.1: and the app's own count of file syncs and renames. Prints what an hour of pricing writes, file by file.
string root = Path.Combine(Path.GetTempPath(), "nf-diskwrites-" + Guid.NewGuid().ToString("N")[..8]);

try {
	GamerFarm.Log.Suppressed = true;
	var (hour, wayOut) = await DiskWriteHarness.PricingRun.RunAsync(root);
	Console.WriteLine($"gamer.farm {GamerFarm.Build.Version}: an hour of pricing (360 lookups) wrote");
	Console.Write(DiskWriteHarness.PricingRun.Report(hour));
	Console.WriteLine("and the way out after it:");
	Console.Write(DiskWriteHarness.PricingRun.Report(wayOut));

	if (DiskWriteHarness.PricingRun.HourOps is { } h) {
		Console.WriteLine($"the app's own count, the hour: {h.Saves} saves, {h.Syncs} file syncs, {h.Renames} renames");
	}

	if (DiskWriteHarness.PricingRun.HourOpsByGroup is { } g) {
		foreach ((string group, (int saves, int syncs, int renames)) in g.OrderByDescending(static kv => kv.Value.Syncs + kv.Value.Renames).ThenBy(static kv => kv.Key, StringComparer.Ordinal)) {
			Console.WriteLine($"  {group,-20} {saves,4} saves {syncs,4} syncs {renames,4} renames");
		}
	}

	if (DiskWriteHarness.PricingRun.WayOutOps is { } w) {
		Console.WriteLine($"and the way out: {w.Saves} saves, {w.Syncs} file syncs, {w.Renames} renames");
	}
} finally {
	try {
		Directory.Delete(root, true);
	} catch (IOException) {
	}
}
