using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// MULTOS ALU viewer, phase 1. A synthetic unprotected ALU (test PAN, synthetic
// IMK) built here: MCD, code, data (internal area holding the derived MK-AC,
// then the READ RECORD templates), DIR, FCI (contact + contactless), no
// signature, no KTU.
public class AluTests
{
	private const string Pan = "4761340000000019", Psn = "01";
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private static string T(string tag, string v) => Ber.Make(tag, v);
	private static string Ascii(string s) => HexUtil.Hex(System.Text.Encoding.ASCII.GetBytes(s));
	private static string Len2(string hex) => (hex.Length / 2).ToString("X4");

	internal static byte[] Build(bool withKey = true, bool padded = false)
	{
		string mk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		string internalArea = "5A00005A0000" + (withKey ? mk + "0000" + mk + "0000" : "") + new string('A', 64) + "01020304";
		string rec1 = T("70", T("57", Pan + "D30122011234567890123F") + T("5F20", Ascii("TEST/CARD")));
		string rec2 = T("70", T("5A", Pan) + T("5F34", Psn) + T("5F24", "301231") + T("8C", "9F02069F03069F1A0295055F2A029A039C019F3704") + T("9F07", "FF00") + T("DF34", "0102"));
		string data = internalArea + rec1 + "AA" + rec2 + "55AA";
		string dir = T("61", T("4F", "A0000000031010") + T("50", Ascii("Visa Debit")) + T("73", T("DF14", Ascii("vsdc_6.1.2"))));
		string fci1 = T("6F", T("84", "A0000000031010") + T("A5", T("50", Ascii("Visa Debit")) + T("87", "01")));
		string fci2 = T("6F", T("84", "A0000000031010") + T("A5", T("50", Ascii("Visa Debit")) + T("9F38", "9F66049F02069F3704")));
		string fci = (fci1.Length / 2).ToString("X2") + fci1 + (fci2.Length / 2).ToString("X2") + fci2 + (padded ? "000000" : "");
		string code = "080039040074288304";
		string alu = new string('0', 16) + Len2(code) + code + Len2(data) + data + Len2(dir) + dir + Len2(fci) + fci + "0000" + "0000";
		return HexUtil.Bytes(alu);
	}

	private static KeyProfileStore Store(bool withProfile)
	{
		var store = KeyProfileStore.Load(Path.Combine(Path.GetTempPath(), "alu_keys_" + Guid.NewGuid().ToString("N") + ".json"));
		if (withProfile) store.Upsert(new KeyProfile { Name = "Visa test", Bins = new() { "476134" }, ImkAc = Imk });
		return store;
	}

	[Fact]
	public void The_records_of_an_ALU_are_read_and_their_lengths_fill_the_file()
	{
		Assert.True(AluFile.TryParse(Build(padded: true), out var a, out var err), err);
		Assert.False(a.Protected);
		Assert.False(a.McdBound);
		Assert.Equal(9, a.Code.Length);
		Assert.Equal("A0000000031010", a.Aid);
		Assert.Equal((Pan, Psn), (a.Pan, a.Psn));
		Assert.Equal(2, a.FciEntries.Count);
		Assert.Equal(2, a.Records.Count);
		Assert.Equal(new[] { "57", "5F20" }, AluFile.StrictTlv(a.Records[0].Body)!.Select(t => t.Tag));
		Assert.Contains("DF34", AluFile.StrictTlv(a.Records[1].Body)!.Select(t => t.Tag));   // a proprietary tag is accepted
		Assert.Single(a.InternalAreas());                                                    // the 1–2 byte flags between records are not an area
	}

	[Fact]
	public void A_file_whose_records_do_not_fill_it_is_not_an_ALU()
	{
		var b = Build().Concat(new byte[] { 0x01 }).ToArray();
		Assert.False(AluFile.TryParse(b, out _, out var err));
		Assert.Contains("ALU records end", err);
		Assert.False(AluFile.TryParse(new byte[10], out _, out _));
	}

	[Fact]
	public void Sensitive_values_are_masked()
	{
		Assert.Equal("47613400XXXX0019", Sensitive.Value("5A", Pan));
		Assert.Equal("47613400XXXX0019D30122011234567890123", Sensitive.Value("57", Pan + "D30122011234567890123F"));   // only the PAN is masked
		Assert.False(Sensitive.IsSensitive("5F20"));                                                                     // the name is shown
		Assert.Equal("%B47613400XXXX0019^TEST/CARD^3012", Sensitive.Value("56", Ascii($"%B{Pan}^TEST/CARD^3012")));
		Assert.Equal("•••• •••• (16 bytes)  KCV ABC123", Sensitive.Key(16, "ABC123"));
		string masked = Sensitive.MaskTlvHex(T("5A", Pan) + T("5F24", "301231"));
		Assert.DoesNotContain(Pan, masked);
		Assert.Equal((T("5A", Pan) + T("5F24", "301231")).Length, masked.Length);   // same layout, digits hidden
		Assert.Contains("5F2403301231", masked);
	}

	[Fact]
	public void The_viewer_shows_the_data_in_the_parser_format_masked_and_keys_by_KCV_only()
	{
		using var screen = new AluScreen { KeyStore = Store(withProfile: true) };
		Assert.True(screen.Load(Build(), $"{Pan}_PRIMARY_Visa.alu", quiet: true));
		string all = screen.ExportText();
		string mk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		Assert.DoesNotContain(Pan, all);                         // never the full PAN, not even from the file name
		Assert.DoesNotContain(mk, all, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain(Imk, all);
		Assert.DoesNotContain(new string('A', 32), all);         // the internal area is not displayed
		Assert.Contains("Tag:   5A, Tag Name: ", all);           // the Parser's line format
		Assert.Matches(@"Tag:   5A, Tag Name: [^,]+, Length: 08, Value: 47613400XXXX0019  -->  47613400XXXX0019 \[PAN Verified\]", all);
		Assert.Contains("PAN: 47613400XXXX0019, Separator: D", all);   // track 2: only the PAN masked
		Assert.Contains("1234567890123", all);                  // discretionary data shown
		Assert.Contains("TEST/CARD", all);                      // the name is shown
		Assert.Contains("Record: 2, Offset: ", all);
		Assert.Contains("SELECT response 2 (contactless)", all);
		Assert.Contains($"KCV {EmvCrypto.Kcv(mk)}  [Found at data offset 0x0006]", all);
		Assert.Contains("unprotected ALU (no signature, no KTU)", screen.Summary);

		// what the pane shows for every node is masked too
		void Walk(System.Windows.Forms.TreeNodeCollection nodes)
		{
			foreach (System.Windows.Forms.TreeNode n in nodes)
			{
				string d = screen.TextOf(n);
				Assert.DoesNotContain(Pan, d);
				Assert.DoesNotContain(mk, d, StringComparison.OrdinalIgnoreCase);
				Walk(n.Nodes);
			}
		}
		Walk(screen.Nodes);
	}

	[Fact]
	public void Without_a_key_profile_the_keys_are_not_identified_and_a_wrong_IMK_is_reported()
	{
		using var none = new AluScreen { KeyStore = Store(withProfile: false) };
		Assert.True(none.Load(Build(), "x.alu", quiet: true));
		Assert.Contains("No issuer key profile matches BIN 476134", none.ExportText());

		using var other = new AluScreen { KeyStore = Store(withProfile: true) };
		Assert.True(other.Load(Build(withKey: false), "x.alu", quiet: true));
		Assert.Contains("[Invalid: NOT found in the data]", other.ExportText());
	}

	[Fact]
	public void Bytes_that_are_not_an_ALU_are_refused()
	{
		using var screen = new AluScreen { KeyStore = Store(false) };
		Assert.False(screen.Load(new byte[] { 1, 2, 3 }, "x.bin", quiet: true));
		Assert.Null(screen.Alu);
	}

	[Fact]
	public void Luhn_dates_and_country_and_currency_codes_are_explained()
	{
		string pan = "4761340000000018";                 // fails Luhn
		string rec = T("70", T("5A", pan) + T("5F24", "250131") + T("5F25", "260101") + T("5F28", "0784") + T("9F42", "0784"));
		string data = "5A00005A0000" + new string('A', 64) + rec;
		string dir = T("61", T("4F", "A0000000031010"));
		string alu = new string('0', 16) + "0001" + "08" + Len2(data) + data + Len2(dir) + dir + "0000" + "0000" + "0000";
		using var screen = new AluScreen { KeyStore = Store(false) };
		Assert.True(screen.Load(HexUtil.Bytes(alu), "x.alu", quiet: true));
		string all = screen.ExportText();
		Assert.DoesNotContain(pan, all);
		Assert.Contains("47613400XXXX0018 [Invalid PAN]", all);
		Assert.Contains("31/01/25 (DD/MM/YY) [Card Expired · Invalid: expiry not after the effective date]", all);
		Assert.Contains("01/01/26 (DD/MM/YY) [Card Active · Invalid: effective date not before the expiry]", all);
		Assert.Contains("United Arab Emirates", all);
		Assert.Contains("AED", all);
	}

	[Fact]
	public void A_spare_template_is_listed_without_decoding_and_a_zero_PAN_is_never_verified()
	{
		Assert.Contains("[Invalid PAN: all zeros (not personalised)]", new EmvTlvParser().Describe("5A", "0000000000000000"));
		Assert.Contains("[Invalid PAN: all zeros (not personalised)]", new EmvTlvParser().Describe("57", "0000000000000000D00000000000000000000F"));

		string blank = T("70", T("5A", "0000000000000000") + T("5F24", "000000") + T("5F28", "0000"));
		string real = T("70", T("5A", Pan) + T("5F34", Psn) + T("5F24", "301231"));
		string data = "5A00005A0000" + new string('A', 64) + blank + real;
		string dir = T("61", T("4F", "A0000000031010"));
		string alu = new string('0', 16) + "0001" + "08" + Len2(data) + data + Len2(dir) + dir + "0000" + "0000" + "0000";
		using var screen = new AluScreen { KeyStore = Store(false) };
		Assert.True(screen.Load(HexUtil.Bytes(alu), "x.alu", quiet: true));
		Assert.Equal(Pan, screen.Alu!.Pan);                       // the header PAN comes from the personalised record
		string all = screen.ExportText();
		Assert.Contains("spare template with zero values (listed, not decoded)", all);
		Assert.DoesNotContain("00000000XXXX0000  -->", all);       // the zeros are not decoded
		Assert.DoesNotContain("[Invalid Date]", all);
		Assert.DoesNotContain("[Invalid Country Code]", all);
		Assert.Contains("47613400XXXX0019  -->  47613400XXXX0019 [PAN Verified]", all);   // the real record is
	}
}
