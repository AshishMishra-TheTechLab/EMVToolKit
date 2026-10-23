using System.Numerics;
using System.Text;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The MI Tool++ steps the reader tab now mirrors: ATR decoding, transaction
// log, offline data authentication on the read card, first and second
// GENERATE AC with CDA (SDAD recovery + transaction data hash code), IAD /
// CVR decoding. Everything runs against a scripted card with synthetic keys.
public class CdaAndLogTests
{
	internal sealed class Access { }
	private const string Pan = "4761340000000019", Psn = "01";
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private const string Aid = "A0000000031010";

	private static string T(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;
	private static string NameHex(string s) => HexUtil.Hex(Encoding.ASCII.GetBytes(s));
	private static string SelectApdu(string nameHex) => "00A40400" + (nameHex.Length / 2).ToString("X2") + nameHex + "00";

	[Fact]
	public void Missing_9F4F_is_an_observation_not_an_error()
	{
		var read = new CardReadResult
		{
			Aid = Aid,
			Interface = "contact",
			AppFciRaw = T("6F", T("A5", T("BF0C", T("9F4D", "0B02"))))
		};
		read.Image = CardImage.Build(new List<EmvTlvParser.TlvData>(), TagCatalog.Current.FindByAid(Aid));
		var check = PvtChecks.Run(read, null, TagCatalog.Current).Single(c => c.Id == "R 9F4D 9F4F");
		Assert.Equal(PvtStatus.Warn, check.Status);
		Assert.Contains("Observation", check.Summary);
	}

	private static (string Mod, string Priv) Key(int bits)
	{
		var (n, d) = IpkRequestBuilder.GenerateKey(bits, 3);
		return (Fixed(n, bits / 8), Fixed(d, bits / 8));
	}
	private static string Fixed(BigInteger v, int bytes)
	{
		byte[] raw = v.ToByteArray(isUnsigned: true, isBigEndian: true);
		var p = new byte[bytes];
		Buffer.BlockCopy(raw, 0, p, bytes - raw.Length, raw.Length);
		return Convert.ToHexString(p);
	}

	// A CDA card: CA → issuer → ICC keys, a signed record, a transaction log,
	// GENERATE AC answering with 9F4B instead of 9F26.
	private sealed class CdaCard : ICardTransport
	{
		public string Name => "Scripted"; public string Atr => "3BFF1300FF10008031E06B0455F50227555555555555";
		public readonly List<string> Received = new();
		public readonly string CaMod, CaPriv, IpkMod, IpkPriv, IccMod, IccPriv;
		public readonly string Cert90, Rem92, Cert9F46, Rem9F48, Rec0104;
		public string Aip = "1900";              // CDA + terminal risk + CVM (no EXTERNAL AUTHENTICATE)
		public bool BreakHashCode;               // sign a wrong transaction data hash code
		public int Atc = 0x68;
		public string LastArqc = "";
		public string PdolData = "", Cdol1Data = "";
		private readonly string _udk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		private string _un = "";
		public const string Cdol1 = "9F02069F03069F1A0295055F2A029A039C019F37049F35019F34039F21039F1C08";
		public const string Cdol2 = "910A8A029F3704";
		public const string Pdol = "9F40059F33039F09029F3704";

		public CdaCard()
		{
			(CaMod, CaPriv) = Key(1024); (IpkMod, IpkPriv) = Key(1024); (IccMod, IccPriv) = Key(896);
			Rec0104 = T("5A", Pan) + T("5F24", "301231") + T("5F34", Psn) + T("5F20", NameHex("TEST/CARD")) + T("8C", Cdol1) + T("8D", Cdol2) + T("8E", "00000000000000001F00") + T("9F07", "FF00") + T("9F08", "0002") + T("9F4A", "82");   // AUC and version: Visa requires them on contact
			Cert90 = EmvCertificates.BuildIssuerCert(CaMod, CaPriv, "47613400", "1230", "00001F", IpkMod, "03", out Rem92);
			Cert9F46 = EmvCertificates.BuildIccCert(IpkMod, IpkPriv, Pan, "1230", "00001F", IccMod, "03", Rec0104 + Aip, out Rem9F48);
		}
		public RsaPublicKey CaKey => new() { ModulusHex = CaMod, ExponentHex = "03" };

		public byte[] Transmit(byte[] apdu)
		{
			string a = HexUtil.Hex(apdu);
			Received.Add(a);
			return HexUtil.Bytes(Answer(a));
		}

		private string Answer(string a)
		{
			if (a == SelectApdu(NameHex(EmvCardReader.PseName)))
				return T("6F", T("84", NameHex(EmvCardReader.PseName)) + T("A5", T("88", "01"))) + "9000";
			if (a == "00B2010C00") return T("70", T("61", T("4F", Aid) + T("50", NameHex("TEST CARD")))) + "9000";
			if (a == "00B2020C00") return "6A83";
			if (a == SelectApdu(Aid))
				return T("6F", T("84", Aid) + T("A5", T("50", NameHex("TEST CARD")) + T("9F38", Pdol) + T("BF0C", T("9F4D", "0B02")))) + "9000";
			if (a == "80CA9F4F00") return T("9F4F", "9F02069F36029A03") + "9000";
			if (a == "00B2015C00") return "000000001000" + "0066" + "260924" + "9000";      // log SFI 11 record 1
			if (a == "00B2025C00") return "000000000500" + "0065" + "260923" + "9000";
			if (a == "00B2035C00") return "6A83";
			if (a.StartsWith("80A80000"))
			{
				PdolData = a.Substring(14, a.Length - 16);   // 80A80000 Lc 83 Len <values> 00
				_un = PdolData.Substring(PdolData.Length - 8);
				return T("77", T("82", Aip) + T("94", "08040401" + "10010200")) + "9000";
			}
			if (a == "00B2040C00") return T("70", Rec0104) + "9000";
			if (a == "00B2011400") return T("70", T("8F", "04") + T("90", Cert90) + T("92", Rem92) + T("9F32", "03")) + "9000";
			if (a == "00B2021400") return T("70", T("9F46", Cert9F46) + T("9F47", "03") + T("9F48", Rem9F48) + T("9F49", "9F3704")) + "9000";
			if (a.StartsWith("80AE"))
			{
				int p1 = Convert.ToInt32(a.Substring(4, 2), 16);
				string data = a.Substring(10, a.Length - 12);
				bool second = LastArqc.Length > 0;
				if (!second) { Atc++; Cdol1Data = data; }
				string atc = Atc.ToString("X4");
				bool issuerOk = second && data.Length >= 20 && CheckArpc(data.Substring(0, 20));
				string cid = second ? (issuerOk ? "40" : "00") : "80";
				string cvr = "03" + (second ? "A0" : "80") + "000000";
				string iad = "06" + "01" + "12" + cvr.Substring(0, 8);
				string ac = EmvCrypto.Arqc(EmvCrypto.AcMethod.VisaCvn18, _udk, atc, _un, data + Aip + atc + iad);
				if (!second) LastArqc = ac;
				string tlvs = T("9F27", cid) + T("9F36", atc) + T("9F10", iad);
				if ((p1 & 0x10) == 0) return T("77", tlvs + T("9F26", ac)) + "9000";
				string hashCode = EmvCertificates.TransactionDataHashCode(PdolData, second ? Cdol1Data + data : data, tlvs);
				if (BreakHashCode) hashCode = hashCode.Substring(2) + "00";
				string sdad = EmvCertificates.BuildSdad(IccMod, IccPriv, "0102030405060708", cid, ac, hashCode, _un);
				return T("77", T("9F27", cid) + T("9F36", atc) + T("9F4B", sdad) + T("9F10", iad)) + "9000";
			}
			return "6A82";
		}

		private bool CheckArpc(string data)
		{
			string sk = EmvCrypto.SessionKeyForAc(_udk, Atc.ToString("X4"));
			if (data.Length >= 20 && EmvCrypto.ArpcMethod1(sk, LastArqc, Encoding.ASCII.GetString(HexUtil.Bytes(data.Substring(16, 4)))) == data.Substring(0, 16)) return true;
			return EmvCrypto.ArpcMethod2(sk, LastArqc, data.Substring(8, 8)) == data.Substring(0, 8);   // tag 91 is zero-padded to its CDOL2 length
		}
		public void Dispose() { }
	}

	internal static LiveTransactionResult RunFull(string imk)
	{
		var card = new CdaCard();
		return LiveTransaction.Run(card, Opts(card), new LiveTransactionOptions { ImkAc = imk, Arpc = ArpcChoice.Method2 });
	}

	internal static (ICardTransport Card, ReadOptions Options) CardAndOptions() { var card = new CdaCard(); return (card, Opts(card)); }

	internal static CardReadResult ReadOnlyCard() { var card = new CdaCard(); return EmvCardReader.Read(card, Opts(card)); }

	private static ReadOptions Opts(CdaCard c) => new() { Interface = ReadInterface.Contact, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? c.CaKey : null };

	[Fact]
	public void Reading_decodes_the_ATR_reads_the_log_and_verifies_the_certificates()
	{
		var card = new CdaCard();
		var r = EmvCardReader.Read(card, Opts(card));

		Assert.Contains(r.Trace, l => l.Contains("TS    (3B) direct convention"));
		Assert.Contains(r.Trace, l => l.Contains("TA(1) (13) F=372, D=4"));
		Assert.Contains(r.Trace, l => l.Contains("Historical bytes (15)"));

		Assert.Equal("9F02069F36029A03", r.LogFormat);
		Assert.Equal(2, r.Log.Count);
		Assert.Equal(("9F02", "000000001000"), r.Log[0].Fields[0]);
		Assert.Equal(("9A", "260924"), r.Log[0].Fields[2]);
		Assert.Contains(card.Received, a => a == "00B2025C00");
		Assert.DoesNotContain(card.Received, a => a == "00B2035C00");   // 9F4D says two records

		Assert.True(r.OdaVerified, string.Join("\n", r.Trace));
		Assert.NotNull(r.IccKey);
		Assert.Equal(card.IccMod, r.IccKey!.ModulusHex);
		Assert.Contains(r.Trace, l => l.StartsWith("[Issuer certificate 90] VERIFIED"));
		Assert.Contains(r.Trace, l => l.StartsWith("[ICC certificate 9F46] VERIFIED"));
	}

	[Fact]
	public void Missing_CA_key_is_reported_and_leaves_the_transaction_without_CDA()
	{
		var card = new CdaCard();
		var o = Opts(card); o.CaLookup = (_, _) => null;
		var t = LiveTransaction.Run(card, o, new LiveTransactionOptions { ImkAc = Imk });

		Assert.Contains(t.Read.Warnings, w => w.Contains("CA key RID A000000003 index 04 missing"));
		Assert.False(t.CdaRequested);
		Assert.Contains(card.Received, a => a.StartsWith("80AE8000"));   // ARQC without CDA
		Assert.True(t.ArqcVerified && t.TcVerified, string.Join("\n", t.Summary));
	}

	[Fact]
	public void Full_transaction_with_CDA_on_both_GENERATE_ACs()
	{
		var card = new CdaCard();
		var t = LiveTransaction.Run(card, Opts(card), new LiveTransactionOptions { ImkAc = Imk, Arpc = ArpcChoice.Method2 });

		Assert.True(t.CdaRequested);
		Assert.Contains(card.Received, a => a.StartsWith("80AE9000"));   // ARQC + CDA
		Assert.Contains(card.Received, a => a.StartsWith("80AE5000"));   // TC + CDA
		Assert.True(t.CdaVerified1, string.Join("\n", t.Read.Trace));
		Assert.True(t.ArqcVerified, string.Join("\n", t.Summary));
		Assert.Equal("80", t.Cid1);
		Assert.Contains(t.Summary, s => s.Contains("tag 91 of CDOL2"));
		Assert.True(t.CdaVerified2, string.Join("\n", t.Read.Trace));
		Assert.Equal("40", t.Cid2);
		Assert.True(t.TcVerified);
		Assert.Contains(t.Summary, s => s.StartsWith("CDA passed on the first GENERATE AC"));
		Assert.Contains(t.Read.Trace, l => l.Contains("Transaction data hash code matched"));
		Assert.Contains(t.Read.Trace, l => l.StartsWith("MK-AC = 3DES(IMK)[Y1] || 3DES(IMK)[Y2]"));
		Assert.Contains(t.Read.Trace, l => l.Contains("IAD 060112") && l.Contains("Visa (VIS)"));
		Assert.Contains(t.Read.Trace, l => l.Contains("first GENERATE AC returned ARQC"));
	}

	[Fact]
	public void A_wrong_transaction_data_hash_code_fails_CDA_but_the_cryptogram_still_verifies()
	{
		var card = new CdaCard { BreakHashCode = true };
		var t = LiveTransaction.Run(card, Opts(card), new LiveTransactionOptions { ImkAc = Imk });

		Assert.False(t.CdaVerified1);
		Assert.Contains(t.Summary, s => s.StartsWith("CDA FAILED on the first GENERATE AC"));
		Assert.Contains(t.Read.Trace, line => line.Contains("CDA transaction-data hash MISMATCH"));
		Assert.Contains(t.Read.Trace, line => line.Contains("SDAD envelope hash matched"));
		Assert.True(t.ArqcVerified);   // the AC recovered from the SDAD is still the card's cryptogram
	}

	[Fact]
	public void Terminal_data_overrides_reach_the_PDOL_and_CDOL()
	{
		var card = new CdaCard();
		var o = Opts(card);
		o.Terminal["9F33"] = "20E0C8"; o.Terminal["9F40"] = "8365F200F0"; o.Terminal["9F1C"] = "3132333435363738";
		EmvCardReader.Read(card, o);
		string gpo = card.Received.Single(a => a.StartsWith("80A80000"));
		Assert.Contains("8365F200F0" + "20E0C8" + "0002" + "264A4E88", gpo);
	}

	[Fact]
	public void IAD_decoder_handles_the_CCD_format_B_layout_MI_Tool_shows()
	{
		var d = IadDecoder.Decode("0FB501A801800000000000" + "0000000000000000000000000000" + "00000000000000", "Jaywan");
		Assert.Equal("CCD format B (RuPay / qSPARC)", d.Format);
		Assert.Equal("5", d.Cvn);
		Assert.Equal("01", d.Dki);
		Assert.Equal("A801800000000000", d.Cvr);
		Assert.Contains(d.CvrBits, b => b == "Second GENERATE AC returned ARQC, first GENERATE AC returned ARQC");
		Assert.Contains(d.CvrBits, b => b == "CDA performed");
		Assert.Contains(d.CvrBits, b => b == "Issuer authentication failed in previous transaction");
		Assert.Equal(EmvCrypto.AcMethod.EmvCsk, LiveTransaction.MethodFor("Jaywan", "0FB501A8"));
	}

	[Fact]
	public void SDAD_round_trip_and_tamper_detection()
	{
		var (mod, priv) = Key(1024);
		var icc = new RsaPublicKey { ModulusHex = mod, ExponentHex = "03" };
		string hc = EmvCertificates.TransactionDataHashCode("AABB", "CCDD", "9F270180");
		string sdad = EmvCertificates.BuildSdad(mod, priv, "01020304", "80", "7CDF59468F2FE511", hc, "264A4E88");

		var ok = EmvCertificates.VerifySdad(icc, sdad, "264A4E88", hc);
		Assert.True(ok.Verified, string.Join("\n", ok.Problems));
		Assert.Equal("7CDF59468F2FE511", ok.Ac);
		Assert.Equal("80", ok.Cid);
		Assert.Equal("01020304", ok.IccDynamicNumber);

		Assert.False(EmvCertificates.VerifySdad(icc, sdad, "00000000", hc).Verified);   // wrong UN
		Assert.False(EmvCertificates.VerifySdad(icc, sdad, "264A4E88", hc.Substring(2) + "00").Verified);
	}
}

public class StageResultTests
{
	[Fact]
	public void A_full_CDA_transaction_reports_each_stage_with_its_own_verdict()
	{
		var t = new CdaAndLogTestsAccess().FullTransaction();
		var names = t.Read.Stages.Select(s => s.Name).ToList();
		Assert.Equal(new[] { "Reset and ATR", "Application selection", "Transaction log", "GPO and records", "GET DATA", "Cardholder data", "Processing restrictions", "Offline data authentication",
			"Terminal risk management", "Terminal action analysis", "Cardholder verification",
			"First GENERATE AC with CDA", "Cryptogram validation", "Issuer authentication", "Second GENERATE AC with CDA" }, names);
		Assert.All(t.Read.Stages.Where(s => s.Name.Contains("GENERATE AC") || s.Name is "Cryptogram validation" or "Offline data authentication"), s => Assert.Equal(StageStatus.Pass, s.Status));
		Assert.Equal(StageStatus.Info, t.Read.Stages.Single(s => s.Name == "Issuer authentication").Status);   // tag 91 path: judged by the card on the second AC
		Assert.Contains("CDA passed", t.Read.Stages.Single(s => s.Name == "First GENERATE AC with CDA").Summary);
		Assert.Contains(t.Read.Stages.Single(s => s.Name == "First GENERATE AC with CDA").Evidence, l => l.StartsWith("> GENERATE AC (ARQC + CDA)"));
		Assert.Contains(t.Read.Stages.Single(s => s.Name == "Second GENERATE AC with CDA").Evidence, l => l.StartsWith("> GENERATE AC (TC + CDA)"));
	}

	[Fact]
	public void A_wrong_IMK_fails_the_cryptogram_stage_and_marks_the_rest_not_run()
	{
		var t = new CdaAndLogTestsAccess().WrongImk();
		Assert.Equal(StageStatus.Pass, t.Read.Stages.Single(s => s.Name == "First GENERATE AC with CDA").Status);
		Assert.Equal(StageStatus.Fail, t.Read.Stages.Single(s => s.Name == "Cryptogram validation").Status);
		Assert.Equal(StageStatus.NotRun, t.Read.Stages.Single(s => s.Name == "Issuer authentication").Status);
		Assert.Equal(StageStatus.NotRun, t.Read.Stages.Single(s => s.Name == "Second GENERATE AC").Status);
	}
}

// Small bridge so the stage tests can reuse the CDA card without exposing it.
internal sealed class CdaAndLogTestsAccess
{
	public LiveTransactionResult FullTransaction() => CdaAndLogTests.RunFull("0123456789ABCDEFFEDCBA9876543210");
	public LiveTransactionResult WrongImk() => CdaAndLogTests.RunFull("A1B2C3D4E5F60718293A4B5C6D7E8F91");
	public const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	public static CardReadResult ReadOnly() => CdaAndLogTests.ReadOnlyCard();
}
