using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// UnionPay UICS: PBOC session key, the 07-format IAD, qUICS fDDA format 95.
// Synthetic master key; the expected session keys were computed separately
// with the .NET TripleDES primitive: 3DES(MK)[00..00 || ATC] || 3DES(MK)[00..00 || ~ATC].
public class UnionPayTests
{
	private const string Mk = "0123456789ABCDEFFEDCBA9876543210";

	[Theory]
	[InlineData("0018", "DBE927D1E8BE1D86EE32D2633D91CCCE")]
	[InlineData("02A5", "5AB77CFF06A2669656AAD9F98CDB7A96")]
	public void The_session_key_follows_PBOC(string atc, string expected)
	{
		Assert.Equal(expected, EmvCrypto.SessionKeyForAcUnionPay(Mk, atc));
		Assert.Equal(expected, EmvCrypto.AcKey(EmvCrypto.AcMethod.UnionPay, Mk, atc, "00000000"));
	}

	[Fact]
	public void The_cryptogram_is_the_MAC_of_the_minimum_set_AIP_ATC_and_CVR_under_that_key()
	{
		// amount, other amount, country, TVR, currency, date, type, UN || AIP || ATC || CVR (4)
		string data = "000000000100" + "000000000000" + "0392" + "0000000000" + "0392" + "010101" + "00" + "01020304" + "3C00" + "0018" + "03A0B000";
		string sk = EmvCrypto.SessionKeyForAcUnionPay(Mk, "0018");
		Assert.Equal(EmvCrypto.Mac(sk, data, padMethod2: true), EmvCrypto.Arqc(EmvCrypto.AcMethod.UnionPay, Mk, "0018", "01020304", data));
	}

	[Fact]
	public void A_UnionPay_card_selects_the_UICS_method_and_its_IAD_decodes_as_UICS()
	{
		Assert.Equal(EmvCrypto.AcMethod.UnionPay, CertificationForm.MethodForScheme("UnionPay"));
		Assert.Equal(EmvCrypto.AcMethod.UnionPay, LiveTransaction.MethodFor("UnionPay", "07010103A0B00001"));
		var d = IadDecoder.Decode("07010103A0B00001", "UnionPay");
		Assert.Equal("UnionPay (UICS)", d.Format);
		Assert.Equal("03A0B000", d.Cvr);
		Assert.Contains(d.CvrBits, b => b == "AC returned in 2nd GENERATE AC: not requested; in 1st GENERATE AC: ARQC");
		Assert.Contains("New card", d.CvrBits);
		Assert.Contains(d.Lines, l => l.Contains("algorithm 01 (PBOC-EMV, 3DES)"));
		Assert.DoesNotContain("M/Chip", d.Format);
	}

	[Fact]
	public void A_qUICS_fDDA_signature_in_format_95_verifies_and_DDA_still_requires_05()
	{
		var card = new ContactlessAndOdaTests.OdaCard();
		var icc = new RsaPublicKey { ModulusHex = card.IccMod, ExponentHex = "03" };
		string dyn = "F43D0A5B" + "000000000100" + "0784";
		string sig = EmvCertificates.BuildDda(card.IccMod, card.IccPriv, "0017", dyn, format: "95");
		var fdda = EmvCertificates.VerifyDda(icc, sig, dyn, fdda: true);
		Assert.True(fdda.Verified, string.Join(" | ", fdda.Problems));
		Assert.Contains(fdda.Lines, l => l.Contains("UnionPay qUICS"));
		Assert.False(EmvCertificates.VerifyDda(icc, sig, dyn).Verified);
		Assert.False(EmvCertificates.VerifyDda(icc, sig, "00000000" + "000000000100" + "0784", fdda: true).Verified);   // the hash still binds the terminal data
	}
}
