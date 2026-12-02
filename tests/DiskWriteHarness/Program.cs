// 2.1.0: see PricingRun. Prints what an hour of pricing writes, file by file.
string root = Path.Combine(Path.GetTempPath(), "nf-diskwrites-" + Guid.NewGuid().ToString("N")[..8]);

try {
	GamerFarm.Log.Suppressed = true;
	var (hour, wayOut) = await DiskWriteHarness.PricingRun.RunAsync(root);
	Console.WriteLine($"gamer.farm {GamerFarm.Build.Version}: an hour of pricing (360 lookups) wrote");
	Console.Write(DiskWriteHarness.PricingRun.Report(hour));
	Console.WriteLine("and the way out after it:");
	Console.Write(DiskWriteHarness.PricingRun.Report(wayOut));
} finally {
	try {
		Directory.Delete(root, true);
	} catch (IOException) {
	}
}
