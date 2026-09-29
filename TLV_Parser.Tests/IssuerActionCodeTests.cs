using System.IO;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// IACs are 5-byte masks over the TVR bits (EMV Book 3 Annex C5).
public class IssuerActionCodeTests
{
	private static string Decode(string tag, string value)
	{
		var p = new EmvTlvParser
		{
			Catalog = TagCatalog.Load(
				Path.Combine(AppContext.BaseDirectory, "TagCatalog"),
				Path.Combine(AppContext.BaseDirectory, "schemes.json"))
		};
		// DGI 0301, 1-byte length, one TLV: tag + 05 + value
		string tlv = tag + "05" + value;
		string input = "0301" + (tlv.Length / 2).ToString("X2") + tlv;
		return p.ParseEmvData(input)[0].Value;
	}

	[Fact]
	public void Denial_0010000000_is_service_not_allowed_only()
	{
		// byte 2 = 0x10 → bit 5
		Assert.Equal(
			"0010000000  -->  Decline offline if: Requested service not allowed for card product",
			Decode("9F0E", "0010000000"));
	}

	[Fact]
	public void Online_BC48BC9800_lists_every_set_bit_in_TVR_order()
	{
		string v = Decode("9F0F", "BC48BC9800");

		Assert.StartsWith("BC48BC9800  -->  Go online if: ", v);
		string[] parts = v.Substring(v.IndexOf(": ") + 2).Split(" | ");
		Assert.Equal(new[]
		{
			// BC
			"Offline data authentication not performed",
			"ICC data missing",
			"Card on terminal exception file",
			"DDA failed",
			"CDA failed",
			// 48
			"Expired application",
			"New card",
			// BC
			"Cardholder verification not successful",
			"PIN Try Limit exceeded",
			"PIN entry required and PIN pad not present or not working",
			"PIN entry required, PIN pad present, but PIN not entered",
			"Online PIN entered",
			// 98
			"Transaction exceeds floor limit",
			"Transaction selected randomly for online processing",
			"Merchant forced transaction online"
		}, parts);
	}

	[Fact]
	public void Default_BC40AC8800_uses_the_unable_to_go_online_lead_in()
	{
		string v = Decode("9F0D", "BC40AC8800");

		Assert.StartsWith("BC40AC8800  -->  Decline when unable to go online if: ", v);
		Assert.Contains("Expired application", v);
		Assert.Contains("Merchant forced transaction online", v);
		Assert.DoesNotContain("New card", v);
		Assert.DoesNotContain("PIN entry required and PIN pad not present", v);
	}

	[Fact]
	public void All_zero_IAC_reports_no_conditions()
	{
		Assert.Equal("0000000000  -->  No conditions set", Decode("9F0E", "0000000000"));
	}

	[Fact]
	public void Wrong_length_is_flagged_invalid()
	{
		var p = new EmvTlvParser
		{
			Catalog = TagCatalog.Load(
				Path.Combine(AppContext.BaseDirectory, "TagCatalog"),
				Path.Combine(AppContext.BaseDirectory, "schemes.json"))
		};
		// 9F0E with a 4-byte value
		string v = p.ParseEmvData("0301079F0E0400100000")[0].Value;
		Assert.Equal("00100000  -->  [Invalid IAC]", v);
	}
}
