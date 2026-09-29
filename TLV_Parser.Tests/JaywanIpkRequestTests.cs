using System.Numerics;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Jaywan's IPK request is the raw public modulus and nothing else, in a binary
// file named <BIN>.bin. The scheme sample is 240 bytes for a 1920-bit key: no
// header, no exponent, no self-signature, and not Base64 text.
public class JaywanIpkRequestTests
{
	private static IpkRequestResult Create(string bin, int bits, string exponent = "03") =>
		IpkRequestBuilder.Create(new IpkRequestInputs
		{
			Scheme = "Jaywan", Rid = "A000000912", CaIndex = "04", Bin = bin,
			Expiry = "1230", LengthBits = bits, ExponentHex = exponent,
			Tracking = "987654", ServiceId = "10100000"   // must be ignored
		});

	[Fact]
	public void Only_Jaywan_uses_the_modulus_only_format()
	{
		Assert.True(IpkRequestBuilder.UsesModulusOnly("Jaywan"));
		foreach (var other in new[] { "Visa", "UnionPay", "Maal", "MasterCard", "Himyan" })
			Assert.False(IpkRequestBuilder.UsesModulusOnly(other));
	}

	[Theory]
	[InlineData("654321",   "654321.bin")]
	[InlineData("43885349", "43885349.bin")]
	public void File_is_named_after_the_BIN(string bin, string expected)
	{
		Assert.Equal(expected, Create(bin, 1024).FileName);
	}

	[Fact]
	public void File_content_is_exactly_the_raw_modulus_like_the_scheme_sample()
	{
		var r = Create("654321", 1920);   // same key size as the sample: 240 bytes

		Assert.Equal("Jaywan", r.Format);
		Assert.Equal(240, r.FileBytes.Length);
		Assert.Equal(r.ModulusHex, Convert.ToHexString(r.FileBytes));

		// A modulus of exactly 1920 bits has its top bit set and is odd,
		// the same two properties the sample file shows (9D ... 1D).
		Assert.True((r.FileBytes[0] & 0x80) != 0);
		Assert.True((r.FileBytes[^1] & 0x01) != 0);
	}

	[Fact]
	public void File_is_binary_not_Base64_text_and_carries_no_other_fields()
	{
		var r = Create("654321", 1024);

		Assert.Equal(128, r.FileBytes.Length);          // Base64 text would be 172 characters
		Assert.Equal("", r.Reference);                  // no tracking number, no index
		Assert.Equal("", r.SelfSignedHex);              // no self-signature
		Assert.Equal("", r.HashHex);
		Assert.DoesNotContain("987654", r.RequestHex);  // tracking input ignored
	}

	[Theory]
	[InlineData("03")]
	[InlineData("010001")]
	public void Generated_key_pair_is_a_working_RSA_pair(string exponent)
	{
		var r = Create("654321", 1024, exponent);

		var n = new BigInteger(Convert.FromHexString(r.ModulusHex), isUnsigned: true, isBigEndian: true);
		var e = new BigInteger(Convert.FromHexString(r.ExponentHex), isUnsigned: true, isBigEndian: true);
		var d = new BigInteger(Convert.FromHexString(r.PrivateExponentHex), isUnsigned: true, isBigEndian: true);

		BigInteger message = 0x1234567890ABCDEF;
		Assert.Equal(message, BigInteger.ModPow(BigInteger.ModPow(message, d, n), e, n));
	}
}
