using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// A DGI whose content is not a tag list (here 9117, where a byte 81 reads as
// "tag 81, length 128" past the end) no longer stops the parse.
public class ParserRawDgiTests
{
	[Fact]
	public void A_DGI_that_is_not_TLV_is_kept_raw_and_the_rest_still_parses()
	{
		string bad = "0102030405060708" + "8180" + "AABBCCDD";                     // 81 80: tag 81, length 128, only 4 bytes follow
		string data = "XEMV" + "0101" + "08" + "5A0847613400000000195F24033012315F3401" + "01"
			.Replace("5A08", "5A08") + "~9117" + (bad.Length / 2).ToString("X2") + bad + "~0201" + "07" + "8C059F02069F03";
		// keep the DGI lengths honest
		data = "XEMV" + Dgi("0101", "5A0847613400000000195F2403301231") + "~" + Dgi("9117", bad) + "~" + Dgi("0102", "8C069F02069F0306");
		var parser = new EmvTlvParser();
		var items = parser.ParseEmvData(data);
		Assert.Contains(items, t => t.Tag == "5A");
		Assert.Contains(items, t => t.Tag == "8C");                                // DGIs after the bad one still parse
		var raw = Assert.Single(items, t => t.NotTlv);
		Assert.Equal("9117", raw.Dgi);
		Assert.Equal(bad, raw.RawValue);
		Assert.Contains("not TLV", raw.TagName);
		Assert.Single(parser.RawDgis);
		Assert.StartsWith("DGI 9117: Value length", parser.RawDgis[0]);
	}

	private static string Dgi(string dgi, string tlv) => dgi + (tlv.Length / 2).ToString("X2") + tlv;
}
