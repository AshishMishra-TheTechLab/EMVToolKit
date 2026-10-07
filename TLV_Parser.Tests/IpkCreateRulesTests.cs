using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Rule set for the Create request form.
public class IpkCreateRulesTests
{
	[Theory]
	[InlineData("Visa",       "413200",   true)]
	[InlineData("Visa",       "41320012", true)]
	[InlineData("Visa",       "512970",   false)]   // a Visa BIN starts with 4
	[InlineData("Visa",       "654321",   false)]
	[InlineData("MasterCard", "512970",   true)]
	[InlineData("MasterCard", "51297012", true)]
	[InlineData("MasterCard", "413200",   false)]   // a MasterCard BIN starts with 5
	[InlineData("MasterCard", "222100",   false)]
	[InlineData("Maal",       "669054",   true)]    // no prefix rule for the other schemes
	[InlineData("UnionPay",   "623456",   true)]
	[InlineData("Jaywan",     "438853",   true)]
	[InlineData("Himyan",     "512970",   true)]
	[InlineData("Visa",       "",         false)]
	public void BIN_must_match_the_scheme_prefix(string scheme, string bin, bool expected)
	{
		Assert.Equal(expected, IpkRequestBuilder.BinMatchesScheme(scheme, bin));
	}

	[Fact]
	public void Only_Visa_and_MasterCard_have_a_BIN_prefix_rule()
	{
		Assert.Equal('4', IpkRequestBuilder.RequiredBinPrefix("Visa"));
		Assert.Equal('5', IpkRequestBuilder.RequiredBinPrefix("MasterCard"));
		foreach (var s in new[] { "UnionPay", "Maal", "Jaywan", "Himyan" })
			Assert.Null(IpkRequestBuilder.RequiredBinPrefix(s));
	}

	// The form no longer asks for a tracking number or an IPK index for the
	// MasterCard layout, but the request needs both 3-byte values to be a valid
	// file, so they are generated.
	[Theory]
	[InlineData("MasterCard")]
	[InlineData("Himyan")]
	public void MasterCard_layout_generates_its_index_and_serial_when_none_are_given(string scheme)
	{
		var r = IpkRequestBuilder.Create(new IpkRequestInputs
		{
			Scheme = scheme, Rid = "A000000004", CaIndex = "F1", Bin = "512970",
			Expiry = "1230", LengthBits = 1024, ExponentHex = "03"
			// Tracking and IpkIndex deliberately left empty, as the form does.
		});

		Assert.Matches("^[0-9]{6}$", r.IpkIndex);
		Assert.Matches("^[0-9]{6}$", r.Reference);
		Assert.Equal($"1-{r.IpkIndex}.sip", r.FileName);
		Assert.Equal($"1-{r.IpkIndex}.hip", r.HashFileName);

		// Index in the clear header and the .hip; serial only in the signed block.
		Assert.StartsWith("512970FF" + r.IpkIndex + "01" + "80" + "01", r.RequestHex);
		Assert.StartsWith("512970FF" + r.IpkIndex + "01", r.HashFileHex);
		string recovered = IpkRequestBuilder.Recover(r.SelfSignedHex, r.ModulusHex, r.ExponentHex);
		Assert.StartsWith("6A11" + "512970FF" + "1230" + r.Reference + "0101" + "80" + "01", recovered);
		Assert.EndsWith(r.HashHex + "BC", recovered);
	}
}
