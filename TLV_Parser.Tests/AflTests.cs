using System.IO;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// AFL = 4-byte entries: SFI<<3 | first record | last record | records signed
// for offline data authentication (EMV Book 3 §10.2).
public class AflTests
{
	private static EmvTlvParser NewParser() => new EmvTlvParser
	{
		Catalog = TagCatalog.Load(
			Path.Combine(AppContext.BaseDirectory, "TagCatalog"),
			Path.Combine(AppContext.BaseDirectory, "schemes.json"))
	};

	private static string Decode(string tag, string value, string prefix = "")
	{
		string tlv = tag + (value.Length / 2).ToString("X2") + value;
		string input = prefix + "9104" + (tlv.Length / 2).ToString("X2") + tlv;
		var items = NewParser().ParseEmvData(input);
		return items[^1].Value;
	}

	[Fact]
	public void Five_entry_AFL_is_decoded_entry_by_entry()
	{
		string v = Decode("94", "0801010010010200100405001801010118020200");

		string[] parts = v.Substring(v.IndexOf("-->") + 5).Split(" | ");
		Assert.Equal(new[]
		{
			"SFI 1: record 1 (DGI 0101), none signed",
			"SFI 2: records 1-2 (DGI 0201-0202), none signed",
			"SFI 2: records 4-5 (DGI 0204-0205), none signed",
			"SFI 3: record 1 (DGI 0301), signed for offline auth",
			"SFI 3: record 2 (DGI 0302), none signed"
		}, parts);
	}

	[Theory]
	[InlineData("10010302", "SFI 2: records 1-3 (DGI 0201-0203), first 2 signed for offline auth")]
	[InlineData("10010303", "SFI 2: records 1-3 (DGI 0201-0203), all signed for offline auth")]
	[InlineData("F0010100", "SFI 30: record 1 (DGI 1E01), none signed")]
	public void Signed_record_counts_and_high_SFIs_are_described(string afl, string expected)
	{
		Assert.Equal($"{afl}  -->  {expected}", Decode("94", afl));
	}

	[Theory]
	[InlineData("080101")]        // not a multiple of 4 bytes
	[InlineData("09010100")]      // low 3 bits of byte 1 set
	[InlineData("08000100")]      // first record 0
	[InlineData("08030100")]      // last < first
	[InlineData("08010103")]      // more signed records than records
	[InlineData("00010100")]      // SFI 0
	public void Malformed_AFL_is_flagged(string afl)
	{
		Assert.EndsWith("[Invalid AFL]", Decode("94", afl));
	}

	[Fact]
	public void Scheme_AFL_tag_from_the_catalogue_is_decoded_too()
	{
		// Maal carries the contactless AFL in D8 (kind "afl" in maal.json).
		string v = Decode("D8", "08010100", prefix: "0101094F07A0000009410010~");
		Assert.Equal("08010100  -->  SFI 1: record 1 (DGI 0101), none signed", v);
	}

	[Fact]
	public void D8_is_not_treated_as_an_AFL_for_other_schemes()
	{
		// MasterCard D8 is "AIP (PayPass)", so it must stay raw.
		string v = Decode("D8", "08010100", prefix: "0101094F07A0000000041010~");
		Assert.Equal("08010100", v);
	}
}
