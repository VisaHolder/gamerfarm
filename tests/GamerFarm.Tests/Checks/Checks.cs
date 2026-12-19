/// <summary>The checks' own count and PASS/FAIL line.</summary>
internal static partial class Checks {
	internal static int Fails;

	internal static void Check(string name, bool ok, string detail = "") {
		Fails += ok ? 0 : 1;
		Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  (" + detail + ")" : "")}");
	}
}
