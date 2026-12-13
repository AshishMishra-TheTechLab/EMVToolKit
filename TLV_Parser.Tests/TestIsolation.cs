using System.Runtime.CompilerServices;
using TLV_Parser;

namespace TLV_Parser.Tests;

// Tests never read or write the user's own issuer set-up: the store lives in a
// fresh temporary file for the whole test run.
internal static class TestIsolation
{
	[ModuleInitializer]
	internal static void Init()
	{
		IssuerStore.DefaultPath = Path.Combine(Path.GetTempPath(), "tlv-issuer-" + Guid.NewGuid().ToString("N") + ".json");
	}
}
