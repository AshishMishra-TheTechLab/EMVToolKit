using System.Numerics;
using System.Text;
using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// EMV-mode contactless (the GPO carries the cryptogram and an fDDA signature),
// the stand-alone ODA run, and the progress callback. Synthetic keys, test BIN.
public class ContactlessAndOdaTests
{
	private const string Pan = "4761340000000019", Psn = "01", Aid = "A0000000031010";
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private static string T(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;
	private static string NameHex(string s) => HexUtil.Hex(Encoding.ASCII.GetBytes(s));
	private static string SelectApdu(string nameHex) => "00A40400" + (nameHex.Length / 2).ToString("X2") + nameHex + "00";
	private static (string, string) Key(int bits) { var (n, d) = IpkRequestBuilder.GenerateKey(bits, 3); return (Fixed(n, bits / 8), Fixed(d, bits / 8)); }
	private static string Fixed(BigInteger v, int bytes) { byte[] raw = v.ToByteArray(isUnsigned: true, isBigEndian: true); var p = new byte[bytes]; Buffer.BlockCopy(raw, 0, p, bytes - raw.Length, raw.Length); return Convert.ToHexString(p); }

	// A qVSDC-style card: PPSE, PDOL with TTQ/amount/country/TVR/currency/date/type/UN,
	// GPO answers with 82, 94, 57, 9F10, 9F26 (or 9F4B for fDDA), 9F27, 9F36, 9F6C.
	internal sealed class QvsdcCard : ICardTransport
	{
		public string Name => "Contactless"; public string Atr => "3B8F8001804F0CA000000306030001000000006A";
		private static readonly (string, string) Stray = Key(896);
		public bool Fdda, TwoCerts, BreakSecondKey;   // TwoCerts: a contact ICC certificate sits in the records before the contactless one; BreakSecondKey: fDDA signed with a key no certificate carries
		public readonly List<string> Received = new();
		public readonly string CaMod, CaPriv, IpkMod, IpkPriv, IccMod, IccPriv, Cert90, Rem92, Cert9F46, Rem9F48, Rec, OtherCert9F46, OtherRem9F48;
		private readonly string _udk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		private int _atc = 0x10;
		private readonly string Aip;
		private const string Pdol = "9F66049F02069F03069F1A0295055F2A029A039C019F3704";

		public QvsdcCard(string aip = "2000")
		{
			Aip = aip;
			(CaMod, CaPriv) = Key(1024); (IpkMod, IpkPriv) = Key(1024); (IccMod, IccPriv) = Key(896);
			var (otherMod, _) = Key(896);

			Rec = T("5A", Pan) + T("5F24", "301231") + T("5F34", Psn) + T("5F20", NameHex("TEST/CARD")) + T("8F", "04") + T("9F69", "0100000000000000") + T("9F4A", "82");
			Cert90 = EmvCertificates.BuildIssuerCert(CaMod, CaPriv, "47613400", "1230", "00001F", IpkMod, "03", out Rem92);
			Cert9F46 = EmvCertificates.BuildIccCert(IpkMod, IpkPriv, Pan, "1230", "00001F", IccMod, "03", Rec + Aip, out Rem9F48);
			// The other interface's certificate: valid over the same static data, but its key signs nothing here.
			OtherCert9F46 = EmvCertificates.BuildIccCert(IpkMod, IpkPriv, Pan, "1230", "00001E", otherMod, "03", Rec + Aip, out OtherRem9F48);
		}
		public RsaPublicKey CaKey => new() { ModulusHex = CaMod, ExponentHex = "03" };

		public byte[] Transmit(byte[] apdu) { string a = HexUtil.Hex(apdu); Received.Add(a); return HexUtil.Bytes(Answer(a)); }
		private string Answer(string a)
		{
			if (a == SelectApdu(NameHex(EmvCardReader.PpseName))) return T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", T("61", T("4F", Aid) + T("50", NameHex("VISA")))))) + "9000";
			if (a == SelectApdu(Aid)) return T("6F", T("84", Aid) + T("A5", T("50", NameHex("VISA")) + T("9F38", Pdol))) + "9000";
			if (a.StartsWith("80A80000"))
			{
				string pdolData = a.Substring(14, a.Length - 16);
				string un = pdolData.Substring(pdolData.Length - 8), amount = pdolData.Substring(8, 12), currency = pdolData.Substring(46, 4);   // after 9F66(4) 9F02(6) 9F03(6) 9F1A(2) 95(5)
				_atc++;
				string atc = _atc.ToString("X4");
				string iad = "06011203800000";
				string ac = EmvCrypto.Arqc(EmvCrypto.AcMethod.VisaCvn18, _udk, atc, un, pdolData.Substring(8) + Aip + atc + iad);   // minimum set: after the TTQ
				bool odaAsked = (Convert.ToInt32(pdolData.Substring(0, 2), 16) & 0x01) != 0;   // TTQ byte 1 bit 1: the terminal wants fDDA
				string body = T("82", Aip) + T("94", "08010101" + (TwoCerts ? "10010300" : "10010200")) + T("57", Pan + "D30122011000031200000F") + T("9F10", iad) + T("9F27", "80") + T("9F36", atc) + T("9F6C", "0000");
				var (sigMod, sigPriv) = BreakSecondKey ? Stray : (IccMod, IccPriv);
				body += Fdda && odaAsked ? T("9F4B", EmvCertificates.BuildDda(sigMod, sigPriv, "01020304", un + amount + currency + "0100000000000000")) + T("9F26", ac) : T("9F26", ac);
				return T("77", body) + "9000";
			}
			if (a == "00B2010C00") return T("70", Rec) + "9000";
			if (a == "00B2011400") return T("70", T("90", Cert90) + T("92", Rem92) + T("9F32", "03")) + "9000";
			if (a == "00B2021400") return T("70", TwoCerts ? T("9F46", OtherCert9F46) + T("9F47", "03") + T("9F48", OtherRem9F48) : T("9F46", Cert9F46) + T("9F47", "03") + T("9F48", Rem9F48)) + "9000";
			if (a == "00B2031400" && TwoCerts) return T("70", T("9F46", Cert9F46) + T("9F47", "03") + T("9F48", Rem9F48)) + "9000";
			return "6A82";
		}
		public void Dispose() { }
	}

	[Fact]
	public void fDDA_is_requested_only_when_offline_data_authentication_is_planned()
	{
		var card = new QvsdcCard { Fdda = true };
		var t = LiveTransaction.Run(card, Opts(card.CaKey), new LiveTransactionOptions { ImkAc = Imk, Oda = OdaChoice.None });
		Assert.StartsWith("B6", card.Received.Single(a => a.StartsWith("80A8")).Substring(14));   // TTQ without the ODA bit
		Assert.DoesNotContain(t.Read.Stages, s => s.Name.StartsWith("Dynamic data authentication"));
		Assert.True(t.ArqcVerified);

		var again = new QvsdcCard { Fdda = true };
		var t2 = LiveTransaction.Run(again, Opts(again.CaKey), new LiveTransactionOptions { ImkAc = Imk, Oda = OdaChoice.Auto });
		Assert.StartsWith("B6", again.Received.Single(a => a.StartsWith("80A8")).Substring(14));   // not even with ODA on Auto: no fDDA in a transaction
		Assert.DoesNotContain(t2.Read.Stages, s => s.Name.StartsWith("Dynamic data authentication"));
		var oda = new QvsdcCard { Fdda = true };
		var t3 = LiveTransaction.RunOda(oda, Opts(oda.CaKey), null);
		Assert.StartsWith("B7", oda.Received.Single(a => a.StartsWith("80A8")).Substring(14));      // the ODA-only run asks for it
		Assert.Equal(StageStatus.Pass, t3.Read.Stages.Single(s => s.Name == "Dynamic data authentication (fDDA)").Status);
		var read = EmvCardReader.Read(new QvsdcCard { Fdda = true }, Opts(card.CaKey));
		Assert.True(read.GpoAc == null || read.GpoAc.Sdad.Length == 0);   // a plain read never asks the card to sign (no 9F4B in the GPO response)
	}

	[Fact]
	public void A_qVSDC_card_without_CDOLs_passes_processing_restrictions_and_a_kernel_bit_in_AIP_byte_2_is_an_observation()
	{
		var card = new QvsdcCard("2020") { Fdda = true };
		var t = LiveTransaction.RunOda(card, Opts(card.CaKey), null);
		var pr = t.Read.Stages.Single(s => s.Name == "Processing restrictions");
		Assert.NotEqual(StageStatus.Fail, pr.Status);
		Assert.DoesNotContain("8C", pr.Summary);
		var aip = t.Read.Checks.Single(c => c.Id == "GPO 011");
		Assert.Equal(PvtStatus.Warn, aip.Status);
		Assert.Contains("contactless kernels", aip.Summary);
	}

	[Fact]
	public void fDDA_tries_every_ICC_certificate_on_the_card_and_names_the_one_that_signs()
	{
		var card = new QvsdcCard { Fdda = true, TwoCerts = true };
		var t = LiveTransaction.RunOda(card, Opts(card.CaKey), null);
		var fdda = t.Read.Stages.Single(s => s.Name == "Dynamic data authentication (fDDA)");
		Assert.True(fdda.Status == StageStatus.Pass, fdda.Summary);
		Assert.Contains("second 9F46", fdda.Summary);
		Assert.Contains(t.Read.Trace, l => l.Contains("The first ICC key does not open the fDDA signature"));
	}

	// A contact card with DDA and CDA (AIP 3900): the certificate chain in SFI 2,
	// INTERNAL AUTHENTICATE answered with a DDA signature, GENERATE AC with 9F4B.
	internal sealed class OdaCard : ICardTransport
	{
		public string Name => "Scripted"; public string Atr => "3B00";
		public readonly List<string> Received = new();
		public readonly string CaMod, CaPriv, IpkMod, IpkPriv, IccMod, IccPriv, Cert90, Rem92, Cert9F46, Rem9F48, Rec0104, Ssad93;
		private readonly string Aip;
		public bool VaryIdn;          // a fresh ICC dynamic number per signature (a fixed one otherwise)
		private int _idn;
		private int _atc = 0x68; private string _pdol = "", _un = "";
		private readonly string _udk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		private const string Cdol1 = "9F02069F03069F1A0295055F2A029A039C019F37049F35019F34039F21039F1C08", Cdol2 = "910A8A029F3704", Pdol = "9F3704";

		public OdaCard(string aip = "3900", bool withSda = false, string track57 = "")
		{
			Aip = aip;
			(CaMod, CaPriv) = Key(1024); (IpkMod, IpkPriv) = Key(1024); (IccMod, IccPriv) = Key(896);
			Rec0104 = (track57.Length > 0 ? T("57", track57) : "") + T("5A", Pan) + T("5F24", "301231") + T("5F34", Psn) + T("5F20", NameHex("TEST/CARD")) + T("8F", "04") + T("8C", Cdol1) + T("8D", Cdol2) + T("9F4A", "82") + T("9F49", "9F3704");
			Cert90 = EmvCertificates.BuildIssuerCert(CaMod, CaPriv, "47613400", "1230", "00001F", IpkMod, "03", out Rem92);
			Cert9F46 = EmvCertificates.BuildIccCert(IpkMod, IpkPriv, Pan, "1230", "00001F", IccMod, "03", Rec0104 + Aip, out Rem9F48);
			Ssad93 = withSda ? EmvCertificates.BuildSsad(IpkMod, IpkPriv, "DAC1", Rec0104 + Aip) : "";
		}
		private string Idn() => VaryIdn ? (++_idn).ToString("X4") + "A1B2C3D4E5F6".Substring(0, 8) : "0102030405060708";
		public RsaPublicKey CaKey => new() { ModulusHex = CaMod, ExponentHex = "03" };

		public byte[] Transmit(byte[] apdu) { string a = HexUtil.Hex(apdu); Received.Add(a); return HexUtil.Bytes(Answer(a)); }
		private string Answer(string a)
		{
			if (a == SelectApdu(NameHex(EmvCardReader.PpseName))) return T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", T("61", T("4F", Aid))))) + "9000";
			if (a == SelectApdu(Aid)) return T("6F", T("84", Aid) + T("A5", T("50", NameHex("VISA")) + T("9F38", Pdol))) + "9000";
			if (a.StartsWith("80A80000")) { _pdol = a.Substring(14, a.Length - 16); _un = _pdol.Substring(_pdol.Length - 8); return T("77", T("82", Aip) + T("94", Ssad93.Length > 0 ? "0804040110010300" : "0804040110010200")) + "9000"; }
			if (a == "00B2040C00") return T("70", Rec0104) + "9000";
			if (a == "00B2011400") return T("70", T("90", Cert90) + T("92", Rem92) + T("9F32", "03")) + "9000";
			if (a == "00B2031400" && Ssad93.Length > 0) return T("70", T("93", Ssad93)) + "9000";   // own record: EMV records are at most 254 bytes
			if (a == "00B2021400") return T("70", T("9F46", Cert9F46) + T("9F47", "03") + T("9F48", Rem9F48)) + "9000";
			if (a.StartsWith("00880000")) return "80" + HexUtil.BerLength(IccMod.Length / 2) + EmvCertificates.BuildDda(IccMod, IccPriv, Idn(), a.Substring(10, a.Length - 12)) + "9000";
			if (a.StartsWith("80AE"))
			{
				int p1 = Convert.ToInt32(a.Substring(4, 2), 16);
				string data = a.Substring(10, a.Length - 12);
				_atc++;
				string atc = _atc.ToString("X4"), cid = "80", iad = "06011203800000";
				string ac = EmvCrypto.Arqc(EmvCrypto.AcMethod.VisaCvn18, _udk, atc, _un, data + Aip + atc + iad);
				string tlvs = T("9F27", cid) + T("9F36", atc) + T("9F10", iad);
				if ((p1 & 0x10) == 0) return T("77", tlvs + T("9F26", ac)) + "9000";
				string sdad = EmvCertificates.BuildSdad(IccMod, IccPriv, "0102030405060708", cid, ac, EmvCertificates.TransactionDataHashCode(_pdol, data, tlvs), _un);
				return T("77", T("9F27", cid) + T("9F36", atc) + T("9F4B", sdad) + T("9F10", iad)) + "9000";
			}
			return "6A82";
		}
		public void Dispose() { }
	}

	// A PayPass M/Chip profile as seen in a UL PVT report: PPSE, no PDOL (GPO data 83 00),
	// AIP 19 80 (CVM, TRM, CDA, EMV contactless; no DDA), AFL 10 01 01 01 10 02 04 00,
	// CDOL1 with 9F45 / 9F4C / 9F7C, INTERNAL AUTHENTICATE unsupported, CDA in the GENERATE AC.
	internal sealed class PayPassCard : ICardTransport
	{
		public string Name { get; set; } = "Contactless"; public string Atr { get; set; } = "3B8E800180318066B1840C016E01830090001C";
		public readonly List<string> Received = new();
		public readonly string CaMod, CaPriv, IpkMod, IpkPriv, IccMod, IccPriv, Cert90, Rem92, Cert9F46, Rem9F48, Rec0201;
		private const string PpAid = "A0000000041010", PpPan = "5413330000000019", Aip = "1980";
		private int _atc = 0x03; private string _un = "";
		private readonly string _udk = EmvCrypto.DeriveMasterKey(PpPan, Psn, Imk);
		private const string Cdol1 = "9F02069F03069F1A0295055F2A029A039C019F37049F35019F45029F4C089F34039F21039F7C14", Cdol2 = "910A8A0295059F37049F4C08";

		public string? NameHexOverride;   // null: TEST/CARD; "": no 5F20 on the card
		public bool Lost;                 // the card leaves the field at the first command after the ATR
		public bool PpseLabel = true; public string PpseLabelText = "Mastercard";
		public string PpseKernel = "";   // 9F2A in the PPSE entry; empty = absent   // the label in the PPSE entry (often absent on real cards)
		public PayPassCard(string cvmRules = "4203" + "1E03" + "1F03", string? track1Dd = null)
		{
			(CaMod, CaPriv) = Key(1024); (IpkMod, IpkPriv) = Key(1024); (IccMod, IccPriv) = Key(896);
			Rec0201 = T("57", PpPan + "D30102011519250F") + T("5A", PpPan) + T("5F24", "301031") + T("5F25", "251019") + T("5F28", "0512") + T("5F34", Psn)
				+ (track1Dd != null ? T("9F1F", NameHex(track1Dd)) : "")
				+ T("8C", Cdol1) + T("8D", Cdol2) + T("8E", "0000000000000000" + cvmRules) + T("9F07", "FF00") + T("9F08", "0002")
				+ T("9F0D", "B450840000") + T("9F0E", "0000000000") + T("9F0F", "B470848000") + T("9F42", "0512") + T("9F4A", "82");
			Cert90 = EmvCertificates.BuildIssuerCert(CaMod, CaPriv, "541333FF", "1230", "00001F", IpkMod, "03", out Rem92);
			Cert9F46 = EmvCertificates.BuildIccCert(IpkMod, IpkPriv, PpPan, "1230", "00001F", IccMod, "03", Rec0201 + Aip, out Rem9F48);
		}
		public RsaPublicKey CaKey => new() { ModulusHex = CaMod, ExponentHex = "03" };

		public byte[] Transmit(byte[] apdu) { if (Lost) throw new PcscException(0x8010002F); string a = HexUtil.Hex(apdu); Received.Add(a); return HexUtil.Bytes(Answer(a)); }
		private string Answer(string a)
		{
			if (a == SelectApdu(NameHex(EmvCardReader.PpseName))) return T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", T("61", T("4F", PpAid) + (PpseLabel ? T("50", NameHex(PpseLabelText)) : "") + T("87", "01") + (PpseKernel.Length > 0 ? T("9F2A", PpseKernel) : ""))))) + "9000";
			if (a == SelectApdu(PpAid)) return T("6F", T("84", PpAid) + T("A5", T("50", NameHex("Mastercard")) + T("87", "01") + T("5F2D", NameHex("en")) + T("9F11", "01") + T("9F12", NameHex("Mastercard")) + T("BF0C", T("9F4D", "0B0A")))) + "9000";
			if (a.StartsWith("80A80000")) { return T("77", T("82", Aip) + T("94", "1001010110020400")) + "9000"; }
			if (a == "80CA9F4F00") return T("9F4F", "9F02069F27019F1A025F2A029A039C019F36029F5206DF3E01") + "9000";
			if (a.StartsWith("00B2") && a.EndsWith("5C00")) return "6A83";
			if (a == "00B2011400") return T("70", Rec0201) + "9000";
			if (a == "00B2021400") return T("70", T("8F", "04") + T("90", Cert90) + T("92", Rem92) + T("9F32", "03")) + "9000";
			if (a == "00B2031400") return T("70", T("9F46", Cert9F46) + T("9F47", "03") + T("9F48", Rem9F48)) + "9000";
			if (a == "00B2041400") return T("70", (NameHexOverride == "" ? "" : T("5F20", NameHexOverride ?? NameHex("TEST/CARD"))) + T("9F14", "00") + T("9F23", "00")) + "9000";
			if (a.StartsWith("00880000")) return "6D00";
			if (a.StartsWith("80AE"))
			{
				int p1 = Convert.ToInt32(a.Substring(4, 2), 16);
				string data = a.Substring(10, a.Length - 12);
				_un = data.Substring(2 * (6 + 6 + 2 + 5 + 2 + 3 + 1), 8);
				_atc++;
				string atc = _atc.ToString("X4"), cid = "80", iad = "0110A04000240000010200000000000000FF";
				string ac = EmvCrypto.Arqc(EmvCrypto.AcMethod.VisaCvn18, _udk, atc, _un, data + Aip + atc + iad);
				string tlvs = T("9F27", cid) + T("9F36", atc) + T("9F10", iad);
				if ((p1 & 0x10) == 0) return T("77", tlvs + T("9F26", ac)) + "9000";
				string sdad = EmvCertificates.BuildSdad(IccMod, IccPriv, "0102030405060708", cid, ac, EmvCertificates.TransactionDataHashCode("", data, tlvs), _un);
				return T("77", T("9F27", cid) + T("9F36", atc) + T("9F4B", sdad) + T("9F10", iad)) + "9000";
			}
			return "6A82";
		}
		public void Dispose() { }
	}

	[Fact]
	public void ODA_run_on_a_PayPass_MChip_card_skips_DDA_and_verifies_CDA_from_the_GENERATE_AC()
	{
		var card = new PayPassCard();
		var t = LiveTransaction.RunOda(card, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000004" && idx == "04" ? card.CaKey : null }, null);

		Assert.True(t.OdaOnly);
		var oda = t.Read.Stages.Single(s => s.Name == "Offline data authentication");
		Assert.True(oda.Status == StageStatus.Pass, oda.Summary + " | " + string.Join(" | ", t.Read.Trace.Where(l => l.Contains('!') || l.Contains("FAILED") || l.Contains("Static"))));
		Assert.Equal(StageStatus.NotRun, t.Read.Stages.Single(s => s.Name == "Dynamic data authentication").Status);
		Assert.Equal(StageStatus.Pass, t.Read.Stages.Single(s => s.Name == "Combined DDA/AC (CDA)").Status);
		Assert.True(t.CdaVerified1);
		Assert.DoesNotContain(card.Received, a => a.StartsWith("0088"));          // no INTERNAL AUTHENTICATE when the AIP has no DDA
		Assert.StartsWith("80AE9000", card.Received.Single(a => a.StartsWith("80AE")));
		Assert.Contains(t.Read.Checks, c => c.Id == "CDA Decipher SignedDynamicData 001" && c.Status == PvtStatus.Pass);
		Assert.Contains(t.Read.Checks, c => c.Id == "PSE FCI 030" && c.Status == PvtStatus.Pass);
		Assert.Contains(t.Read.Checks, c => c.Id == "R 57 001" && c.Status == PvtStatus.Pass);
		Assert.DoesNotContain(t.Read.Checks, c => c.Status == PvtStatus.Fail);
	}

	[Fact]
	public void ODA_run_without_the_CA_key_says_why_CDA_could_not_be_verified()
	{
		var card = new PayPassCard();
		var t = LiveTransaction.RunOda(card, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88", CaLookup = (rid, idx) => null }, null);
		var cda = t.Read.Stages.Single(s => s.Name == "Combined DDA/AC (CDA)");
		Assert.Equal(StageStatus.Warn, cda.Status);
		Assert.Contains("CA key", cda.Summary);
		Assert.Contains("index 04", cda.Summary);
	}

	// Like a Visa qVSDC / MSD profile with no 5A and no 5F24: the GPO carries
	// 57, 9F26, 9F27, 9F36, 9F10; the single record holds the CVM-less data.
	internal sealed class MsdLikeCard : ICardTransport
	{
		public string Name => "Contactless"; public string Atr => "3B8F8001804F0CA000000306030001000000006A";
		public readonly List<string> Received = new();
		private const string MPan = "4761340000000019", MAid = "A0000000031010";
		private readonly string _udk = EmvCrypto.DeriveMasterKey(MPan, "01", "0123456789ABCDEFFEDCBA9876543210");
		private int _atc = 0x48;
		public byte[] Transmit(byte[] apdu) { string a = HexUtil.Hex(apdu); Received.Add(a); return HexUtil.Bytes(Answer(a)); }
		private static string T(string tag, string v) => tag + HexUtil.BerLength(v.Length / 2) + v;
		private static string NameHex(string s) => HexUtil.Hex(System.Text.Encoding.ASCII.GetBytes(s));
		private static string SelectApdu(string nameHex) => "00A40400" + (nameHex.Length / 2).ToString("X2") + nameHex + "00";
		private string Answer(string a)
		{
			if (a == SelectApdu(NameHex(EmvCardReader.PpseName))) return T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", T("61", T("4F", MAid) + T("50", NameHex("Visa Debit")))))) + "9000";
			if (a == SelectApdu(MAid)) return T("6F", T("84", MAid) + T("A5", T("50", NameHex("Visa Debit")) + T("9F38", "9F66049F02069F03069F1A0295055F2A029A039C019F3704"))) + "9000";
			if (a.StartsWith("80A80000"))
			{
				string pdolData = a.Substring(14, a.Length - 16); string un = pdolData.Substring(pdolData.Length - 8);
				_atc++; string atc = _atc.ToString("X4"), iad = "06010A03A00000";
				string ac = EmvCrypto.Arqc(EmvCrypto.AcMethod.VisaCvn10, _udk, atc, un, pdolData.Substring(8) + "0020" + atc + iad);
				return T("77", T("82", "0020") + T("94", "10010100") + T("57", MPan + "D30122011000031200000F") + T("9F10", iad) + T("9F26", ac) + T("9F27", "80") + T("9F36", atc) + T("9F6C", "0000")) + "9000";
			}
			if (a == "00B2011400") return T("70", T("9F6C", "0000") + T("5F34", "01") + T("9F07", "FF00")) + "9000";
			if (a == "80CA9F3600") return T("9F36", _atc.ToString("X4")) + "9000";
			if (a == "80CA9F1700") return T("9F17", "03") + "9000";
			return "6A82";
		}
		public void Dispose() { }
	}

	internal static LiveTransactionResult RunQvsdcOda() { var card = new QvsdcCard { Fdda = true }; return LiveTransaction.RunOda(card, Opts(card.CaKey), null); }

	private static ReadOptions Opts(RsaPublicKey ca) => new() { Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? ca : null };

	[Fact]
	public void EMV_mode_contactless_completes_at_GPO_and_the_cryptogram_is_verified_over_the_PDOL_data()
	{
		var card = new QvsdcCard();
		var t = LiveTransaction.Run(card, Opts(card.CaKey), new LiveTransactionOptions { ImkAc = Imk });

		Assert.NotNull(t.Read.GpoAc);
		Assert.DoesNotContain(card.Received, a => a.StartsWith("80AE") || a.StartsWith("0082") || a.StartsWith("0088"));   // no GENERATE AC, no EXTERNAL AUTHENTICATE, no INTERNAL AUTHENTICATE
		Assert.True(t.ArqcVerified, string.Join("\n", t.Read.Trace));
		Assert.Contains("PDOL data", t.Method);
		Assert.Equal(StageStatus.Pass, t.Read.Stages.Single(s => s.Name == "First GENERATE AC (in GPO)").Status);
		Assert.Equal(StageStatus.NotRun, t.Read.Stages.Single(s => s.Name == "Issuer authentication").Status);
		Assert.Equal(StageStatus.NotRun, t.Read.Stages.Single(s => s.Name == "Second GENERATE AC").Status);
		Assert.Contains(t.Read.Stages, s => s.Name == "Cardholder verification" && s.Summary.Contains("CTQ"));
	}

	[Fact]
	public void fDDA_signature_in_the_GPO_is_verified_with_the_ICC_key()
	{
		var card = new QvsdcCard { Fdda = true };
		var t = LiveTransaction.RunOda(card, Opts(card.CaKey), null);   // fDDA is checked in the ODA-only run
		var fd = t.Read.Stages.Single(s => s.Name == "Dynamic data authentication (fDDA)");
		Assert.Equal(StageStatus.Pass, fd.Status);
	}

	[Fact]
	public void ODA_run_on_a_contact_CDA_card_does_DDA_and_one_CDA_GENERATE_AC_and_nothing_else()
	{
		var card = new OdaCard();
		var t = LiveTransaction.RunOda(card, Opts(card.CaKey), null);

		Assert.True(t.OdaOnly);
		Assert.Equal(StageStatus.Pass, t.Read.Stages.Single(s => s.Name == "Offline data authentication").Status);
		Assert.Equal(StageStatus.Pass, t.Read.Stages.Single(s => s.Name == "Dynamic data authentication").Status);
		Assert.Equal(StageStatus.Pass, t.Read.Stages.Single(s => s.Name == "Combined DDA/AC (CDA)").Status);
		Assert.Single(card.Received.Where(a => a.StartsWith("80AE")));
		Assert.StartsWith("80AE9000", card.Received.Single(a => a.StartsWith("80AE")));   // ARQC + CDA
		Assert.DoesNotContain(card.Received, a => a.StartsWith("0082"));
		Assert.DoesNotContain(t.Read.Stages, s => s.Name == "Cryptogram validation");
	}

	[Fact]
	public void Progress_callback_sees_every_section_in_order()
	{
		var card = new QvsdcCard();
		var seen = new List<string>();
		var o = Opts(card.CaKey); o.OnSection = seen.Add;
		LiveTransaction.Run(card, o, new LiveTransactionOptions { ImkAc = Imk });
		Assert.Equal("RESET", seen[0]);
		Assert.Contains("APPLICATION SELECTION", seen);
		Assert.Contains("GET PROCESSING OPTIONS", seen);
		Assert.Contains("CONTACTLESS COMPLETION (GPO)", seen);
		Assert.Contains("APPLICATION CRYPTOGRAM VALIDATION", seen);
	}

	[Fact]
	public void The_tab_runs_ODA_and_reports_an_ODA_verdict()
	{
		Exception? failure = null;
		var th = new Thread(() =>
		{
			try
			{
				var card = new OdaCard();
				string dir = Path.Combine(Path.GetTempPath(), "tlv_oda_" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(dir);
				var store = CaKeyStore.Load(Path.Combine(AppContext.BaseDirectory, "ca-keys.json"), Path.Combine(dir, "user.json"));
				store.Add("Visa", "A000000003", "04", card.CaMod, "03", "test");
				using var form = new CardReaderForm { ListOverride = () => new[] { "Scripted" }, ConnectOverride = _ => card, KeyStore = store };
				form.RefreshReaders();
				var t = form.RunOda();
				Assert.NotNull(t);
				// The synthetic card has no CVM list and no 9F07, so its validation checks fail.
				Assert.True(form.VerdictText.StartsWith("VALIDATION FAILED — oda passed"), form.VerdictText);
				Assert.Contains(t!.Read.Stages, s => s.Name.StartsWith("Offline data authentication") && s.Status == StageStatus.Pass);
			}
			catch (Exception ex) { failure = ex; }
		});
		th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}
}

internal static class ContactlessAndOdaTestsAccess
{
	public static LiveTransactionResult RunOda() => ContactlessAndOdaTests.RunQvsdcOda();
}
