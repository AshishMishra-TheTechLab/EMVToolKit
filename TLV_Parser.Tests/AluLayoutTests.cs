using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// ALU phase 2: the internal area's fields are learnt by matching the ALU
// against the XEMV it was personalised from, saved per applet (DIR DF14) and
// applied to later ALUs of that applet. Keys are named but shown by KCV only.
// Synthetic keys and values.
public class AluLayoutTests
{
	private static string T(string tag, string v) => Ber.Make(tag, v);
	private static string Ascii(string s) => HexUtil.Hex(System.Text.Encoding.ASCII.GetBytes(s));
	private static string Len2(string hex) => (hex.Length / 2).ToString("X4");
	private static string D(string dgi, string v) => dgi + (v.Length / 2).ToString("X2") + v;
	private const string K1 = "0123456789ABCDEFFEDCBA9876543210", K2 = "1111222233334444555566667777888A", K3 = "89ABCDEF0123456776543210FEDCBA98";

	private static byte[] Alu(string iacDefault, string applet = "vsdc_test")
	{
		string internalArea = "5A00005A0000" + iacDefault + "00" + "0010000000" + "0000" + K1 + "0000" + K2 + "0000" + K3 + "000000";
		string dir = T("61", T("4F", "A0000000031010") + T("73", T("DF14", Ascii(applet))));
		return HexUtil.Bytes(new string('0', 16) + "0001" + "08" + Len2(internalArea) + internalArea + Len2(dir) + dir + "0000" + "0000" + "0000");
	}

	private static string Xemv(string iacDefault) =>
		"XEMV" + D("0101", T("70", T("9F0D", iacDefault) + T("9F0E", "0010000000") + T("9F07", "0000"))) + "~" + D("8000", K1 + K2 + K3);

	[Fact]
	public void Fields_are_learnt_from_the_perso_data_saved_per_applet_and_reapplied()
	{
		AluLayout.Directory = Path.Combine(Path.GetTempPath(), "alu_layouts_" + Guid.NewGuid().ToString("N"));
		using var screen = new AluScreen { KeyStore = KeyProfileStore.Load(Path.Combine(AluLayout.Directory, "keys.json")) };
		Assert.True(screen.Load(Alu("BC40AC8800"), "a.alu", quiet: true));
		Assert.Equal("vsdc_test", screen.Alu!.AppletId);
		Assert.Contains("unmapped bytes not shown", screen.ExportText());

		int n = screen.MapFrom(Xemv("BC40AC8800"));
		Assert.Equal(5, n);                                           // 9F0D, 9F0E, three keys; 9F07 0000 says nothing
		var layout = AluLayout.Load("vsdc_test")!;
		Assert.Equal(6, layout.Fields.Single(f => f.Tag == "9F0D").Offset);
		Assert.Equal(3, layout.Fields.Count(f => f.Key));
		string all = screen.ExportText();
		Assert.Contains("Tag: 9F0D, Tag Name: ", all);
		Assert.Contains("BC40AC8800  -->", all);                       // decoded like the Parser
		Assert.Contains($"KCV {EmvCrypto.Kcv(K1)}", all);
		foreach (var k in new[] { K1, K2, K3 }) Assert.DoesNotContain(k, all);   // keys never shown

		using var later = new AluScreen { KeyStore = KeyProfileStore.Load(Path.Combine(AluLayout.Directory, "keys.json")) };
		Assert.True(later.Load(Alu("DC4000A800"), "b.alu", quiet: true));   // same applet, other card
		Assert.Contains("DC4000A800  -->", later.ExportText());          // read at the learnt offset
	}

	[Fact]
	public void A_value_found_twice_or_not_at_all_is_not_a_field()
	{
		AluLayout.Directory = Path.Combine(Path.GetTempPath(), "alu_layouts_" + Guid.NewGuid().ToString("N"));
		Assert.True(AluFile.TryParse(Alu("0010000000"), out var alu, out _));   // 9F0D equals 9F0E: both ambiguous
		var layout = AluMapper.Learn(alu, Xemv("0010000000"), "vsdc_test");
		Assert.DoesNotContain(layout.Fields, f => f.Tag is "9F0D" or "9F0E");
		Assert.Equal(3, layout.Fields.Count(f => f.Key));
	}
}
