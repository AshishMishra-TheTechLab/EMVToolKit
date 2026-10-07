using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Known-answer vectors are the worked examples from the Visa / MasterCard IPK
// signing notes (sample BINs 413200 / 512365, public values only). Round-trip
// tests generate a fresh key and recover the self-signed block with the public
// key, which is the first thing a scheme CA does with a request.
public class IpkRequestBuilderTests
{
	// Visa sample: recovered request block, 247 bytes, ending in its 20-byte hash.
	private const string VisaPlain =
		"231010000002413200FF12349876540101F701C3D3C3B26F634CEEF0BCB250D1225A608967D5BB0433A278E8A6C6C1ABE3216D8703377A0C7C6D73AE94A80BA1839CF8D7D62EFAAF901CBB34B67269E3E02E6931180CE3BB6E0CDCA4D423AE095D041D5832DD906880CB0F838FEFBD08D6B03ABF86C9CD8C33440CABBC1E2F396B9DB58F00DDB99E81A1BD146FE531820F56E5323D41C0A97B6EE4B39FF51672EBABA6A2E3144003C841A2C18083EC3689C5BAE14E61C829D1821822AF1D5A1DC5F5F354A2796528238524FD12BB563CE023237D520BBFD3DB4620B1B506FD1AEA9E03B98F748EE6DCC88217DFD7ABDACCCC33772CC613";

	// MasterCard sample: issuer modulus (240 bytes) and recovered request block.
	private const string McModulus =
		"C220B174DC143270FDEACF59FCC13E025EA8E47419E52C5050017E0B409D12E3E318FD5DB1327C35087F6723EA0B5571C148367D875198A8DFDF78755E83352A52B2F6664C75E7A933B0798A808B42B348D379A46DB89415E2790C8984640DE2FAE9F490493571D0272B2852E208E5B893EBFC71F8CD6870FD54E24CEA62CCEF2976DAA3AA59D48C60AE36195ABBC1C70105FEB2E19E8A2B9A3E9790F4E043B66A01A06842B6385F4DE09E68F7633843ADC1F2A986D70E0290A7C92F909DE489DA4C0534920F97828215E49DD52CFB4E93489EA7751BB76315A21A0FD4B66CF1CFEFE2CCF36579779905DE8E7FA582DB";
	private const string McPlain =
		"6A11512365FF123450544A0101F001C220B174DC143270FDEACF59FCC13E025EA8E47419E52C5050017E0B409D12E3E318FD5DB1327C35087F6723EA0B5571C148367D875198A8DFDF78755E83352A52B2F6664C75E7A933B0798A808B42B348D379A46DB89415E2790C8984640DE2FAE9F490493571D0272B2852E208E5B893EBFC71F8CD6870FD54E24CEA62CCEF2976DAA3AA59D48C60AE36195ABBC1C70105FEB2E19E8A2B9A3E9790F4E043B66A01A06842B6385F4DE09E68F7633843ADC1F2A986D70E0290A7C92F909DE489DA4C0534920F97828215E49D4224A4224E4B46862E6263C6B513815631477061BC";

	[Fact]
	public void Visa_request_hash_matches_the_known_answer()
	{
		string body = VisaPlain.Substring(0, VisaPlain.Length - 40);
		string expected = VisaPlain.Substring(VisaPlain.Length - 40);

		Assert.Equal("B98F748EE6DCC88217DFD7ABDACCCC33772CC613", expected);
		Assert.Equal(expected, IpkRequestBuilder.VisaRequestHash(body));
	}

	[Fact]
	public void MasterCard_request_hash_matches_the_known_answer()
	{
		// 11 || BIN || Expiry || Index || 01 || 01 || N || ExpLen  (14 bytes after the 6A header)
		string fields = McPlain.Substring(2, 28);
		string expected = McPlain.Substring(McPlain.Length - 42, 40);

		Assert.Equal("4224A4224E4B46862E6263C6B513815631477061", expected);
		Assert.Equal(expected, IpkRequestBuilder.MasterCardRequestHash(fields + McModulus + "03"));
	}

	[Theory]
	[InlineData("413200",   "413200FF")]
	[InlineData("4132001",  "4132001F")]
	[InlineData("41320012", "41320012")]
	public void BIN_is_right_padded_with_F_to_four_bytes(string bin, string expected)
	{
		Assert.Equal(expected, IpkRequestBuilder.BinField(bin));
	}

	[Theory]
	[InlineData("Visa", true)]
	[InlineData("UnionPay", true)]
	[InlineData("Maal", true)]
	[InlineData("MasterCard", false)]
	[InlineData("Jaywan", false)]
	[InlineData("Himyan", false)]
	public void Tracking_number_applies_only_to_Visa_UnionPay_and_Maal(string scheme, bool expected)
	{
		Assert.Equal(expected, IpkRequestBuilder.UsesTracking(scheme));
	}

	private static IpkRequestInputs Inputs(string scheme, int bits, string exponent) => new()
	{
		Scheme = scheme, Rid = "A000000003", CaIndex = "04",
		Bin = "413200", Expiry = "1230", LengthBits = bits,
		ExponentHex = exponent, Tracking = "987654", ServiceId = "10100000"
	};

	[Theory]
	[InlineData(1024, "03")]
	[InlineData(1024, "010001")]
	[InlineData(1976, "03")]      // 247 bytes: the size in the Visa sample, not a 64-bit multiple
	public void Visa_request_round_trips_through_the_public_key(int bits, string exponent)
	{
		var r = IpkRequestBuilder.Create(Inputs("Visa", bits, exponent));
		int n = bits / 8;

		Assert.Equal("Visa", r.Format);
		Assert.Equal(n * 2, r.ModulusHex.Length);
		Assert.Equal(n * 2, r.SelfSignedHex.Length);

		// File: 22 || N || Modulus || ExpLen || Exp || Tracking || SelfSigned
		Assert.StartsWith("22" + n.ToString("X2") + r.ModulusHex, r.RequestHex);
		Assert.EndsWith("987654" + r.SelfSignedHex, r.RequestHex);
		Assert.Equal(r.RequestHex.Length / 2, r.FileBytes.Length);

		string recovered = IpkRequestBuilder.Recover(r.SelfSignedHex, r.ModulusHex, r.ExponentHex);
		Assert.Equal(r.PlainHex, recovered);
		Assert.StartsWith("2310100000" + "02" + "413200FF" + "1230" + "987654" + "0101", recovered);
		Assert.Equal(IpkRequestBuilder.VisaRequestHash(recovered.Substring(0, recovered.Length - 40)),
					 recovered.Substring(recovered.Length - 40));
	}


	[Fact]
	public void Generated_modulus_is_exactly_the_requested_length()
	{
		foreach (int bits in new[] { 1024, 1152, 1408, 1976 })
		{
			var (n, _) = IpkRequestBuilder.GenerateKey(bits, 3);
			Assert.Equal(bits, (int)n.GetBitLength());
		}
	}
}
