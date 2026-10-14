using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// DGIs 9115 / 9117: 9F26089F27019F3602 is one 9-byte value with no tags inside,
// read as a single block (the parser's original handling). Synthetic PAN (test BIN 476134).
public class ParserTemplateDgiTests
{
	private static string Dgi(string dgi, string tlv) => dgi + (tlv.Length / 2).ToString("X2") + tlv;

	[Fact]
	public void The_9F26_block_is_one_value_and_every_tag_after_it_parses()
	{
		string content = "82020020" + "940420010100" + "57104761340000000019D30122011234567F" + "5F340101" + "9F100706011203000000"
			+ "9F26089F27019F3602"
			+ "9F6C020000" + "9F6E0440700700";
		var parser = new EmvTlvParser();
		var items = parser.ParseEmvData("XEMV" + Dgi("9117", content) + "~" + Dgi("9115", content));
		Assert.Empty(parser.RawDgis);
		foreach (var dgi in new[] { "9117", "9115" })
		{
			var tags = items.Where(t => t.Dgi == dgi).ToList();
			Assert.Equal(new[] { "82", "94", "57", "5F34", "9F10", "9F26", "9F6C", "9F6E" }, tags.Select(t => t.Tag));
			Assert.Equal("9F26089F27019F3602", tags.Single(t => t.Tag == "9F26").RawValue);   // the whole block, no inner tags
			Assert.DoesNotContain(tags, t => t.Tag is "9F27" or "9F36");
			Assert.Equal("06011203000000", tags.Single(t => t.Tag == "9F10").RawValue);
			Assert.Equal("40700700", tags.Single(t => t.Tag == "9F6E").RawValue);
		}
	}

	[Fact]
	public void A_GENERATE_AC_response_still_reads_9F26_with_its_cryptogram()
	{
		var parser = new EmvTlvParser();
		var items = parser.ParseEmvData("XEMV" + Dgi("0101", "9F2701809F360200699F26088857E9CFFF0F03ED"));
		Assert.Equal("8857E9CFFF0F03ED", items.Single(t => t.Tag == "9F26").RawValue);
	}
}
