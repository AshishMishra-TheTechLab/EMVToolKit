using System.Reflection;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The request produced by Create mode must be readable by Sign mode's own
// parser: same file, same tab, two halves of one process.
public class IpkCreateToSignTests
{
	private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public;

	private static object ParseWithSignTab(byte[] file)
	{
		var parse = typeof(IpkSigningForm).GetMethod("ParseIpkRequest", Private)!;
		try { return parse.Invoke(null, new object[] { file })!; }
		catch (TargetInvocationException ex) { throw ex.InnerException!; }
	}

	private static string HexField(object obj, string field)
	{
		var value = obj.GetType().GetField(field, Private)!.GetValue(obj)!;
		return value is byte[] b ? Convert.ToHexString(b) : ((byte)value).ToString("X2");
	}

	[Theory]
	[InlineData("Visa",     "413200",   "413200FF", 1408, "03")]
	[InlineData("UnionPay", "62345678", "62345678", 1152, "03")]
	[InlineData("Maal",     "6690540",  "6690540F", 1976, "03")]
	[InlineData("Visa",     "413200",   "413200FF", 1024, "010001")]
	public void Created_request_is_accepted_by_the_signing_parser(
		string scheme, string bin, string binField, int bits, string exponent)
	{
		var created = IpkRequestBuilder.Create(new IpkRequestInputs
		{
			Scheme = scheme, Rid = "A000000003", CaIndex = "04", Bin = bin, Expiry = "1230",
			LengthBits = bits, ExponentHex = exponent, Tracking = "123456", ServiceId = "10100000"
		});

		object req = ParseWithSignTab(created.FileBytes);

		Assert.Equal(created.ModulusHex, HexField(req, "Modulus"));
		Assert.Equal(exponent, HexField(req, "Exponent"));
		Assert.Equal("123456", HexField(req, "Tracking"));
		Assert.Equal(created.PlainHex, HexField(req, "Decrypted"));

		object inner = req.GetType().GetField("Inner", Private)!.GetValue(req)!;
		Assert.Equal("23", HexField(inner, "Header"));
		Assert.Equal("10100000", HexField(inner, "ServiceId"));
		Assert.Equal("02", HexField(inner, "CertFormat"));
		Assert.Equal(binField, HexField(inner, "Bin"));
		Assert.Equal("1230", HexField(inner, "Expiry"));
		Assert.Equal("123456", HexField(inner, "Tracking"));
		Assert.Equal((bits / 8).ToString("X2"), HexField(inner, "IpkModLen"));
		Assert.Equal(created.HashHex, HexField(inner, "EmbeddedHash"));
	}
}
