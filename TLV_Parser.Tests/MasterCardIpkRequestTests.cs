using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Known-answer vectors: the sample request pair shipped with "MChip IPK Process"
// (test BIN 512970, 1408-bit key). Only public values are used: the request file
// and its hash file. The issuer private key is never needed, because the signed
// block is recovered with the public key, exactly as the scheme CA does.
public class MasterCardIpkRequestTests
{
	private const string SampleSip =
		"512970FF0000B101B001B121EDBBCA623A957FBD432246C24D00A3BC077CCAC7AB78EAD7EE8EE3293C8306F190C4BAAB94A62393D1B27C7F380277274FE3842DD39435BD0F553D25BAA2F8C3BF1EBF42E04B9997BE18E4E41C262A233EE57D49F1556D9A0A44FC2D2E4F2BF5A0DD71E73038EA8CE1C27EFD20E5E17B4BA81229FBE8AC719BAFEA6AC3F005C86D9C9F1A37D6FD7CB1E88E9A6FA6432DA6858ABA00040478025A7DD6A4AC839DE933569122D08222057012BBD083035088F2622F0F303CC5E952147BB5403C89CDE7333A6947BC2FD45730B93D7BAEFC41237C4414C9DEB687CB723CB83E9ED70A420F5D3C1CB5BFE651C7466488F395CA7FBFC975B632842618D7C19B61BA07613A731113612D149F9E06DB44FA7B9AE8D77F50FBDF68521150444F04A8356A6BA2D1E5C34BAB02FD4DEA30065ED3FDF8569FA31AD59555F4A234B0E55B22DAA5EED5289DEA3EB33575F46406CA8212574DD4E11D0EB15C7AB688682A5812";
	private const string SampleHip =
		"512970FF0000B10128A5773D7E3B9509B572BE031100EE8019099320";

	// Inputs stated in the document for this sample.
	private const string BinField = "512970FF", Index = "0000B1", Expiry = "1224", Serial = "000041", Exp = "03";
	private const int N = 0xB0;   // 176 bytes = 1408 bits

	private static string Modulus => SampleSip.Substring((4 + 3 + 3) * 2, N * 2);
	// The signed block published in the document for these inputs. (The sample
	// .sip file carries a different signature that does not verify against its own
	// modulus, so it is used here only for the clear header and the .hip file.)
	private const string DocSelfSigned =
		"629FCE3464911DD61E9ABCACEB43FE5D698241F1E56BA9373234AFF085485762354089DBB5711EF5586E94B6B36759BBAED88CE692BED69A68C37A9176EFDCEFC81C6DDFF62D0CB491BC2CBC26E22F7F2370DA6BFDF39AA3B39120E789111F0EDFBA6C062875F3DB632602A2BB372176A8A18CFB2CDD84895D955D35C4E17EB08F1396210A83329FEF7EAD51462777C70324129ABE4009D2656277A3255E7F8D7B4EBB77AC8FED8DA4DD91BE3B58067D";

	[Fact]
	public void Sample_files_have_the_documented_sizes()
	{
		Assert.Equal(4 + 3 + 1 + 1 + 1 + N + 1 + N, SampleSip.Length / 2);   // 363
		Assert.Equal(4 + 3 + 1 + 20, SampleHip.Length / 2);                  // 28
	}

	[Fact]
	public void Clear_header_matches_the_sample_sip_byte_for_byte()
	{
		string header = IpkRequestBuilder.MasterCardClearHeader(BinField, Index, Modulus, Exp);
		Assert.Equal(SampleSip.Substring(0, SampleSip.Length - N * 2), header);
	}

	[Fact]
	public void Hip_file_matches_the_sample_byte_for_byte()
	{
		string hash = IpkRequestBuilder.MasterCardHipHash(BinField, Index, Modulus, Exp);

		Assert.Equal("28A5773D7E3B9509B572BE031100EE8019099320", hash);
		Assert.Equal(SampleHip, BinField + Index + "01" + hash);
	}

	[Fact]
	public void Signed_block_matches_the_sample_once_recovered_with_the_public_key()
	{
		string recovered = IpkRequestBuilder.Recover(DocSelfSigned, Modulus, Exp);
		string expected = IpkRequestBuilder.MasterCardPlain(BinField, Expiry, Serial, Modulus, Exp);

		Assert.Equal(expected, recovered);
		Assert.StartsWith("6A11512970FF12240000410101B001", recovered);
		Assert.EndsWith("2910CA46940F4612EA463C92F40127029E6F5974" + "BC", recovered);
	}

	[Theory]
	[InlineData("MasterCard")]
	[InlineData("Himyan")]
	public void Created_request_has_the_same_structure_as_the_sample(string scheme)
	{
		var r = IpkRequestBuilder.Create(new IpkRequestInputs
		{
			Scheme = scheme, Rid = "A000000004", CaIndex = "F1", Bin = "512970", Expiry = "1224",
			LengthBits = 1408, ExponentHex = "03", Tracking = "000041", IpkIndex = "0000b1"
		});

		Assert.Equal("MasterCard", r.Format);
		Assert.Equal("1-0000B1.sip", r.FileName);
		Assert.Equal("1-0000B1.hip", r.HashFileName);

		// Binary files of exactly the sample's sizes (not Base64 text).
		Assert.Equal(SampleSip.Length / 2, r.FileBytes.Length);
		Assert.Equal(SampleHip.Length / 2, r.HashFileBytes.Length);
		Assert.Equal(r.RequestHex, Convert.ToHexString(r.FileBytes));

		// Same fixed bytes as the sample; only the key material differs.
		Assert.StartsWith("512970FF" + "0000B1" + "01" + "B0" + "01", r.RequestHex);
		Assert.StartsWith("512970FF" + "0000B1" + "01", r.HashFileHex);

		// The index sits in the clear header, the tracking number in the signed block.
		string recovered = IpkRequestBuilder.Recover(r.SelfSignedHex, r.ModulusHex, r.ExponentHex);
		Assert.Equal(r.PlainHex, recovered);
		Assert.StartsWith("6A11512970FF1224" + "000041" + "0101B001", recovered);
		Assert.DoesNotContain("0000B1", recovered.Substring(0, 30));
		Assert.EndsWith(r.HashHex + "BC", recovered);
	}
}
