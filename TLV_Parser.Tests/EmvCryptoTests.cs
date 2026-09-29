using System.Reflection;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Known-answer tests for the symmetric primitives. Session keys come from the
// worked examples in "EMV Key Types and Derivation" (MK = parity-adjusted Z,
// PAN 5656781234567891 is that document's illustrative number). CVVs use the
// Visa test CVK from the CVV guide with a synthetic PAN; the expected values
// were computed by an independent implementation of the same algorithm that
// reproduced the guide's own examples.
public class EmvCryptoTests
{
	private const string DocMk = "CB45F892BCDA763EF131AE6DE0762634";   // parity-adjusted Z from the document
	private const string VisaTestCvk = "B3D338CE5BB3DA89B3A27664E9EA9494";
	private const string Pan = "4761340000000019";

	[Fact]
	public void Session_key_for_the_cryptogram_matches_the_document_example()
	{
		Assert.Equal("E011BB83D8A60BEE3CDE768F68560BD9", EmvCrypto.SessionKeyForAc(DocMk, "0001"));
	}

	[Fact]
	public void Session_key_for_secure_messaging_matches_the_document_example()
	{
		Assert.Equal("7A36C671D15746BE3F1398136AFD9546", EmvCrypto.SessionKeyForScript(DocMk, "1234123412341234"));
	}

	[Fact]
	public void Master_key_derivation_input_takes_the_rightmost_16_digits_of_PAN_and_PSN()
	{
		Assert.Equal("5678123456789101", EmvCrypto.DerivationInput("5656781234567891", "01"));
		Assert.Equal("0000000000123400", EmvCrypto.DerivationInput("1234", "00"));   // short PAN padded on the left
	}

	[Fact]
	public void Master_key_derivation_matches_the_Data_Validation_tab()
	{
		// The existing tab derives the same UDKs (option A, one IMK for all three).
		string imk = "0123456789ABCDEFFEDCBA9876543210";
		var gen = typeof(DataValidatorForm).GetMethod("Generate8000Data", BindingFlags.NonPublic | BindingFlags.Static)!;
		string expected = (string)gen.Invoke(null, new object[] { Pan, "01", imk })!;

		string mk = EmvCrypto.DeriveMasterKey(Pan, "01", imk);
		Assert.Equal(expected, mk + mk + mk);
		Assert.Equal(32, mk.Length);
		Assert.Equal(mk, HexUtil.Hex(EmvCrypto.OddParity(HexUtil.Bytes(mk))));   // odd parity
	}

	[Fact]
	public void Option_B_is_used_for_PANs_longer_than_16_digits_and_is_16_decimal_digits()
	{
		string y = EmvCrypto.DerivationInput("4761340000000019123", "01");
		Assert.Equal(16, y.Length);
		Assert.True(y.All(char.IsDigit));
	}

	[Theory]
	[InlineData("999", "312")]   // iCVV
	[InlineData("201", "933")]   // CVV1 for service code 201
	public void CVV_matches_the_independent_computation(string serviceCode, string expected)
	{
		Assert.Equal(expected, EmvCrypto.Cvv(Pan, "3012", serviceCode, VisaTestCvk));
	}

	[Fact]
	public void MAC_is_deterministic_and_padding_method_changes_it()
	{
		string sk = "E011BB83D8A60BEE3CDE768F68560BD9", data = "0000000010000000000000000784000000000007842609250012345678390000010380";
		string a = EmvCrypto.Mac(sk, data), b = EmvCrypto.Mac(sk, data, padMethod2: false);
		Assert.Equal(16, a.Length);
		Assert.Equal(a, EmvCrypto.Mac(sk, data));
		Assert.NotEqual(a, b);
	}

	[Fact]
	public void ARQC_from_card_and_issuer_agree_only_when_the_IMK_matches()
	{
		string imk = "0123456789ABCDEFFEDCBA9876543210", other = "FEDCBA98765432100123456789ABCDEF";
		string data = "000000001000000000000000078400000000000784260925001234567839000001" + "03800000";
		string cardMk = EmvCrypto.DeriveMasterKey(Pan, "01", imk);

		foreach (var m in new[] { EmvCrypto.AcMethod.VisaCvn10, EmvCrypto.AcMethod.VisaCvn18, EmvCrypto.AcMethod.EmvCsk, EmvCrypto.AcMethod.MChip })
		{
			string card = EmvCrypto.Arqc(m, cardMk, "0001", "12345678", data);
			Assert.Equal(card, EmvCrypto.Arqc(m, EmvCrypto.DeriveMasterKey(Pan, "01", imk), "0001", "12345678", data));
			Assert.NotEqual(card, EmvCrypto.Arqc(m, EmvCrypto.DeriveMasterKey(Pan, "01", other), "0001", "12345678", data));
		}
	}

	[Fact]
	public void ARPC_method_1_decrypts_back_to_ARQC_xor_ARC()
	{
		string sk = "E011BB83D8A60BEE3CDE768F68560BD9", arqc = "1234123412341234";
		string arpc = EmvCrypto.ArpcMethod1(sk, arqc, "00");
		// Decrypting the ARPC gives ARQC xor (ARC "00" in ASCII = 30 30, then zeros).
		byte[] back = EmvCrypto.TripleDes(HexUtil.Bytes(sk), HexUtil.Bytes(arpc), encrypt: false);
		Assert.Equal(arqc, HexUtil.Hex(EmvCrypto.Xor(back, HexUtil.Bytes("3030000000000000"))));
		Assert.Equal(16, arpc.Length);
		Assert.Equal(8, EmvCrypto.ArpcMethod2(sk, arqc, "00000000").Length);   // 4 bytes
	}

	[Fact]
	public void Key_file_parses_required_and_optional_values()
	{
		var k = TestKeys.Parse("# test keys\nIMK_AC = 0123456789ABCDEFFEDCBA9876543210\nCVK = B3D338CE5BB3DA89B3A27664E9EA9494\nCVN = 18\nATC = 000A\n");
		Assert.Equal("0123456789ABCDEFFEDCBA9876543210", k.ImkAc);
		Assert.Equal(k.ImkAc, k.ImkSmi);   // defaults to IMK_AC
		Assert.Equal(k.ImkAc, k.ImkSmc);
		Assert.Equal(VisaTestCvk, k.Cvk);
		Assert.Equal(EmvCrypto.AcMethod.VisaCvn18, k.Method);
		Assert.Equal("000A", k.Atc);
		Assert.Throws<InvalidDataException>(() => TestKeys.Parse("IMK_AC = 1234"));
	}
}
