using System.Numerics;
using System.Reflection;
using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// A complete synthetic Visa card image with a real certificate chain, so the
// static checks (and the certificate verifiers under them) are proven against
// data whose correct answer is known. Everything here is generated: test BIN,
// Luhn-valid synthetic PAN, freshly generated RSA keys.
public class CertificationTests
{
	private const string Aid = "A0000000031010";
	private static readonly string Pan = WithLuhn("476134000000001");   // 16 digits

	private sealed class Fixture
	{
		public string CaMod = "", CaPriv = "", IpkMod = "", IpkPriv = "", IccMod = "", IccPriv = "";
		public string Rec0101 = "", Rec0201 = "", Rec0202 = "", Aip = "3900", Afl = "0801010110010200";
		public string Cert90 = "", Rem92 = "", Cert9F46 = "", Rem9F48 = "";
		public RsaPublicKey CaKey => new() { ModulusHex = CaMod, ExponentHex = "03" };
	}

	private static readonly Lazy<Fixture> Fx = new(BuildFixture);

	// ── fixture ──────────────────────────────────────────────────────────
	private static Fixture BuildFixture()
	{
		var f = new Fixture();
		(f.CaMod, f.CaPriv) = Key(1024);
		(f.IpkMod, f.IpkPriv) = Key(1024);   // 128 > 1024/8 - 36: exercises the 92 remainder
		(f.IccMod, f.IccPriv) = Key(1024);   // 128 > 128 - 42:    exercises the 9F48 remainder

		string track2 = Pan + "D" + "3012" + "201" + "0000000000F";
		if (track2.Length % 2 == 1) track2 += "F";

		// SFI 1 record 1: application data, all of it signed
		string rec1 =
			T("5A", Pan) + T("5F24", "301231") + T("5F25", "260101") + T("5F34", "01") + T("57", track2) + T("5F30", "0201") +
			T("8E", "000000000000000041031F03") + T("9F0D", "BC40AC8800") + T("9F0E", "0010000000") + T("9F0F", "BC48BC9800") +
			T("8C", "9F02069F03069F1A0295055F2A029A039C019F3704") + T("8D", "8A029F3704") + T("9F07", "FF00") + T("9F08", "008C") +
			T("5F28", "0784") + T("9F42", "0784") + T("9F4A", "82");
		f.Rec0101 = rec1;

		string staticData = rec1 + f.Aip;   // SFI 1 rec 1 content + AIP (9F4A = 82)

		f.Cert90 = EmvCertificates.BuildIssuerCert(f.CaMod, f.CaPriv, "47613400", "1230", "000001", f.IpkMod, "03", out f.Rem92);
		f.Cert9F46 = EmvCertificates.BuildIccCert(f.IpkMod, f.IpkPriv, Pan, "1230", "000002", f.IccMod, "03", staticData, out f.Rem9F48);

		f.Rec0201 = T("8F", "04") + T("90", f.Cert90) + T("92", f.Rem92) + T("9F32", "03");
		f.Rec0202 = T("9F46", f.Cert9F46) + T("9F47", "03") + T("9F48", f.Rem9F48) + T("9F49", "9F3704");
		return f;
	}

	private static string Perso(Fixture f, string? rec0101 = null, string? afl = null, string? rec0201 = null,
								string? rec0203 = null, string? rec0202 = null, string? aip = null,
								string? contactless = null)
	{
		string fci = T("84", Aid) + T("A5", T("50", "5669736120446562697420") + T("87", "01"));
		string gpo = T("82", aip ?? f.Aip) + T("94", afl ?? f.Afl);
		return "XEMV" +
			Dgi("9102", fci) + "~" + Dgi("9104", gpo) + "~" +
			Dgi("0101", T("70", rec0101 ?? f.Rec0101)) + "~" +
			Dgi("0201", T("70", rec0201 ?? f.Rec0201)) + "~" +
			Dgi("0202", T("70", rec0202 ?? f.Rec0202)) + "~" +
			(rec0203 == null ? "" : Dgi("0203", T("70", rec0203)) + "~") +
			(contactless ?? "") +
			"800030" + string.Concat(Enumerable.Repeat("0123456789ABCDEF", 6));   // DGI 8000: 48 dummy key bytes (not a DES weak key)
	}

	private static List<CheckResult> Run(string perso, RsaPublicKey? ca, out CardImage img)
	{
		var p = new EmvTlvParser
		{
			Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json"))
		};
		var parsed = p.ParseEmvData(perso);
		img = CardImage.Build(parsed, p.Scheme);
		return CertificationEngine.RunStatic(img, new CertificationOptions { CaKey = ca, CaKeyLabel = "test CA" });
	}

	private static CheckResult Get(List<CheckResult> r, string id) => r.Single(x => x.Id == id);

	// ── card image ───────────────────────────────────────────────────────
	[Fact]
	public void Card_image_reads_files_records_and_key_fields()
	{
		var f = Fx.Value;
		Run(Perso(f), null, out var img);

		Assert.Equal("Visa", img.SchemeName);
		Assert.Equal(Aid, img.Aid);
		Assert.Equal(Pan, img.PanDigits);
		Assert.Equal("301231", img.Expiry);
		Assert.Equal(f.Aip, img.Aip);
		Assert.Equal(f.Afl, img.Afl);
		Assert.Equal(3, img.Records.Count);
		Assert.True(img.Records[(1, 1)].Wrapped70);
		Assert.Equal(f.Rec0101, img.Records[(1, 1)].ContentHex);
		Assert.True(img.HasContact);
		Assert.False(img.HasContactless);
		Assert.Contains("8000", img.Dgis);
		Assert.Contains(img.Summary(), s => s.Label == "Records" && s.Value == "SFI 1: 1 · SFI 2: 2");
		Assert.StartsWith("DDA/CDA · CA index 04 · IPK 1024-bit", img.OdaMethod());
	}

	[Fact]
	public void Static_data_to_be_authenticated_is_signed_records_plus_AIP()
	{
		var f = Fx.Value;
		Run(Perso(f), null, out var img);
		var notes = new List<string>();
		Assert.Equal(f.Rec0101 + f.Aip, img.StaticDataToBeAuthenticated(img.Afl, notes));
		Assert.Contains(notes, n => n.StartsWith("SFI 1 record 1"));
		Assert.Contains(notes, n => n.Contains("AIP"));
	}

	// ── all checks on a correct card ─────────────────────────────────────
	[Fact]
	public void Correct_card_passes_every_check_that_can_run()
	{
		var f = Fx.Value;
		var r = Run(Perso(f), f.CaKey, out _);

		Assert.Equal(13, r.Count);
		foreach (var id in new[] { "S-03", "S-04", "S-05", "S-06", "S-07", "S-08", "S-09", "S-10", "S-11", "S-14" })
			Assert.True(Get(r, id).Status == CheckStatus.Pass, $"{id}: {Get(r, id).Summary}\n{string.Join("\n", Get(r, id).Evidence)}");

		Assert.Equal(CheckStatus.NotRun, Get(r, "S-02").Status);   // no PSE/PPSE in the input
		Assert.Equal(CheckStatus.Pass, Get(r, "S-12").Status);     // structure only; derivation is K-01
		Assert.Equal(CheckStatus.NotRun, Get(r, "S-13").Status);   // no limit pairs in this profile
	}

	[Fact]
	public void Certificate_chain_evidence_shows_every_level()
	{
		var f = Fx.Value;
		var s11 = Get(Run(Perso(f), f.CaKey, out _), "S-11");

		Assert.Contains(s11.Evidence, e => e.StartsWith("[Issuer certificate 90] VERIFIED"));
		Assert.Contains(s11.Evidence, e => e.StartsWith("[ICC certificate 9F46 — contact") && e.EndsWith("VERIFIED"));
		Assert.Contains(s11.Evidence, e => e.Contains("SFI 1 record 1"));
		Assert.Contains(s11.Evidence, e => e.Contains("Issuer identifier 47613400"));
	}

	// ── failures the checks must catch ───────────────────────────────────
	[Fact]
	public void Without_a_CA_key_the_chain_check_is_not_run_not_failed()
	{
		var f = Fx.Value;
		var s11 = Get(Run(Perso(f), null, out _), "S-11");
		Assert.Equal(CheckStatus.NotRun, s11.Status);
		Assert.Contains("No CA key for RID A000000003 index 04", s11.Summary);
	}

	[Fact]
	public void Wrong_CA_key_fails_at_the_issuer_certificate()
	{
		var f = Fx.Value;
		var (otherMod, _) = Key(1024);
		var s11 = Get(Run(Perso(f), new RsaPublicKey { ModulusHex = otherMod, ExponentHex = "03" }, out _), "S-11");

		Assert.Equal(CheckStatus.Fail, s11.Status);
		Assert.Contains("Issuer certificate does not verify", s11.Summary);
	}

	[Fact]
	public void Record_edited_after_signing_fails_the_ICC_certificate_but_not_the_issuer()
	{
		var f = Fx.Value;
		// Change IAC-Denial inside the signed record: the ICC cert hash no longer covers it.
		string edited = f.Rec0101.Replace(T("9F0E", "0010000000"), T("9F0E", "0010000001"));
		Assert.NotEqual(f.Rec0101, edited);

		var s11 = Get(Run(Perso(f, rec0101: edited), f.CaKey, out _), "S-11");

		Assert.Equal(CheckStatus.Fail, s11.Status);
		Assert.Contains(s11.Evidence, e => e.StartsWith("[Issuer certificate 90] VERIFIED"));
		Assert.Contains(s11.Evidence, e => e.StartsWith("[ICC certificate 9F46 — contact") && e.EndsWith("FAILED"));
		Assert.Contains(s11.Evidence, e => e.Contains("signed static data changed after signing"));
	}

	[Fact]
	public void AFL_pointing_at_a_missing_record_fails()
	{
		var f = Fx.Value;
		var s05 = Get(Run(Perso(f, afl: "0801010110010300"), f.CaKey, out _), "S-05");   // SFI 2 records 1-3, only 2 exist
		Assert.Equal(CheckStatus.Fail, s05.Status);
		Assert.Contains("SFI 2 record 3", s05.Summary);
	}

	[Fact]
	public void Track2_that_disagrees_with_the_PAN_fails()
	{
		var f = Fx.Value;
		string otherPan = WithLuhn("476134000000002");
		string badTrack = f.Rec0101.Replace(Pan + "D3012201", otherPan + "D3012201");
		var s06 = Get(Run(Perso(f, rec0101: badTrack), null, out _), "S-06");
		Assert.Equal(CheckStatus.Fail, s06.Status);
		Assert.Contains("Track 2 PAN differs", s06.Summary);
	}

	[Fact]
	public void AIP_claiming_SDA_without_signed_static_data_fails()
	{
		var f = Fx.Value;
		string perso = Perso(f).Replace(T("82", "3900"), T("82", "7900"));   // set the SDA bit
		var s04 = Get(Run(perso, null, out _), "S-04");
		Assert.Equal(CheckStatus.Fail, s04.Status);
		Assert.Contains("SDA is on but signed static data (93) is missing", s04.Summary);
	}

	[Fact]
	public void Signed_static_data_verifies_when_present()
	{
		var f = Fx.Value;
		// SDA on: AIP 7900. The AIP is part of the signed static data, so both the
		// SSAD and the ICC certificate must be built for this AIP.
		string aip = "7900", staticData = f.Rec0101 + aip;
		string ssad = EmvCertificates.BuildSsad(f.IpkMod, f.IpkPriv, "0000", staticData);
		string icc = EmvCertificates.BuildIccCert(f.IpkMod, f.IpkPriv, Pan, "1230", "000002", f.IccMod, "03", staticData, out string rem);
		string rec0202 = T("9F46", icc) + T("9F47", "03") + T("9F48", rem) + T("9F49", "9F3704");
		// 93 goes in its own record (a DGI holds at most 255 bytes) and the AFL grows to cover it.
		string perso = Perso(f, aip: aip, rec0202: rec0202, rec0203: T("93", ssad), afl: "0801010110010300");

		var r = Run(perso, f.CaKey, out _);
		foreach (var id in new[] { "S-04", "S-05", "S-11" })
			Assert.True(Get(r, id).Status == CheckStatus.Pass, $"{id}: {Get(r, id).Summary}\n{string.Join("\n", Get(r, id).Evidence)}");
		Assert.Contains(Get(r, "S-11").Evidence, e => e.StartsWith("[Signed static data 93 — contact") && e.EndsWith("VERIFIED"));
	}

	// A dual-interface card: the contactless side has its own AIP/AFL (DGI 9105),
	// its own signed record (SFI 3 record 1) and its own ICC certificate
	// (SFI 3 record 2). Its 9F46 must differ from the contact one and still verify.
	private static string ContactlessSide(Fixture f, string clAip, out string clRec0301, bool tamperAfterSigning = false)
	{
		clRec0301 = T("5A", Pan) + T("5F24", "301231") + T("9F07", "FF00") + T("9F6C", "0000") + T("9F4A", "82");
		string staticData = clRec0301 + clAip;
		string cert = EmvCertificates.BuildIccCert(f.IpkMod, f.IpkPriv, Pan, "1230", "000003", f.IccMod, "03", staticData, out string rem);
		if (tamperAfterSigning) clRec0301 = clRec0301.Replace(T("9F6C", "0000"), T("9F6C", "0001"));
		string rec0302 = T("9F46", cert) + T("9F47", "03") + T("9F48", rem);
		string clGpo = T("82", clAip) + T("94", "1801010118020200");   // SFI 3: rec 1 signed, rec 2 not
		return Dgi("9105", clGpo) + "~" + Dgi("0301", T("70", clRec0301)) + "~" + Dgi("0302", T("70", rec0302)) + "~";
	}

	[Fact]
	public void Dual_interface_card_has_two_ICC_certificates_and_both_verify()
	{
		var f = Fx.Value;
		string cl = ContactlessSide(f, "2000", out _);
		var r = Run(Perso(f, contactless: cl), f.CaKey, out var img);

		Assert.True(img.HasContactless);
		Assert.Equal("1801010118020200", img.ContactlessAfl);
		Assert.Equal("2000", img.ContactlessAip);
		Assert.Equal(2, img.All("9F46").Distinct().Count());

		var s11 = Get(r, "S-11");
		Assert.True(s11.Status == CheckStatus.Pass, s11.Summary + "\n" + string.Join("\n", s11.Evidence));
		Assert.Contains("2 ICC certificates", s11.Summary);
		Assert.Contains(s11.Evidence, e => e.StartsWith("[ICC certificate 9F46 — contact, DGI 0202] VERIFIED"));
		Assert.Contains(s11.Evidence, e => e.StartsWith("[ICC certificate 9F46 — contactless, DGI 0302] VERIFIED"));

		var s14 = Get(r, "S-14");
		Assert.Equal(CheckStatus.Pass, s14.Status);   // two different 9F46 values are expected, not a conflict
		Assert.Contains(s14.Evidence, e => e.Contains("9F46") && e.Contains("one per interface"));
	}

	[Fact]
	public void Contactless_record_edited_after_signing_fails_only_the_contactless_certificate()
	{
		var f = Fx.Value;
		string cl = ContactlessSide(f, "2000", out _, tamperAfterSigning: true);
		var s11 = Get(Run(Perso(f, contactless: cl), f.CaKey, out _), "S-11");

		Assert.Equal(CheckStatus.Fail, s11.Status);
		Assert.Contains(s11.Evidence, e => e.StartsWith("[ICC certificate 9F46 — contact, DGI 0202] VERIFIED"));
		Assert.Contains(s11.Evidence, e => e.StartsWith("[ICC certificate 9F46 — contactless, DGI 0302] FAILED"));
	}

	// The padded case: an ICC key shorter than the certificate's key field
	// (NIC ≤ NI − 42) is stored padded with BB, and the hash covers the padding.
	// Here a 1024-bit ICC key sits under a 1408-bit issuer key (134-byte field).
	[Fact]
	public void Short_ICC_key_padded_inside_the_certificate_verifies()
	{
		var f = Fx.Value;
		var (ipkMod, ipkPriv) = Key(1408);
		string cert90 = EmvCertificates.BuildIssuerCert(f.CaMod, f.CaPriv, "47613400", "1230", "000009", ipkMod, "03", out string rem92);
		string staticData = f.Rec0101 + f.Aip;
		string cert9F46 = EmvCertificates.BuildIccCert(ipkMod, ipkPriv, Pan, "1230", "000010", f.IccMod, "03", staticData, out string rem9F48);
		Assert.Equal("", rem9F48);   // 128 ≤ 176 − 42: no remainder, BB padding instead

		string rec0201 = T("8F", "04") + T("90", cert90) + T("92", rem92) + T("9F32", "03");
		string rec0202 = T("9F46", cert9F46) + T("9F47", "03") + T("9F49", "9F3704");
		var s11 = Get(Run(Perso(f, rec0201: rec0201, rec0202: rec0202), f.CaKey, out _), "S-11");

		Assert.True(s11.Status == CheckStatus.Pass, s11.Summary + "\n" + string.Join("\n", s11.Evidence));
		Assert.Contains(s11.Evidence, e => e.Contains("ICC key 1024-bit"));
	}

	[Fact]
	public void Certificate_in_a_record_read_by_both_AFLs_is_verified_against_the_interface_it_signs()
	{
		var f = Fx.Value;
		// Put the contactless certificate in SFI 2 record 3, which the contact AFL
		// (SFI 2 records 1-3) also reads, so the first guess is "contact".
		string clRec = T("5A", Pan) + T("5F24", "301231") + T("9F6C", "0000") + T("9F4A", "82");
		string clCert = EmvCertificates.BuildIccCert(f.IpkMod, f.IpkPriv, Pan, "1230", "000011", f.IccMod, "03", clRec + "2000", out string rem);
		string rec0203 = T("9F46", clCert) + T("9F47", "03") + T("9F48", rem);
		string clSide = Dgi("9105", T("82", "2000") + T("94", "18010101")) + "~" + Dgi("0301", T("70", clRec)) + "~";

		var s11 = Get(Run(Perso(f, afl: "0801010110010300", rec0203: rec0203, contactless: clSide), f.CaKey, out _), "S-11");

		Assert.True(s11.Status == CheckStatus.Pass, s11.Summary + "\n" + string.Join("\n", s11.Evidence));
		Assert.Contains(s11.Evidence, e => e.StartsWith("[ICC certificate 9F46 — contact, DGI 0202] VERIFIED"));
		Assert.Contains(s11.Evidence, e => e.StartsWith("[ICC certificate 9F46 — contactless, DGI 0203] VERIFIED"));
	}

	// Three AFLs (contact, MSD, qVSDC-style): the contactless guess lands on the
	// MSD pair, so the certificate is found by searching every AFL/AIP pairing
	// and the evidence names the pairing it signs.
	[Fact]
	public void Certificate_signing_another_AFL_AIP_pairing_is_found_and_the_pairing_reported()
	{
		var f = Fx.Value;
		string clRec = T("5A", Pan) + T("5F24", "301231") + T("9F4A", "82");
		string clCert = EmvCertificates.BuildIccCert(f.IpkMod, f.IpkPriv, Pan, "1230", "000012", f.IccMod, "03", clRec + "2000", out string rem);
		string rec0203 = T("9F46", clCert) + T("9F47", "03") + T("9F48", rem);
		string clSide = Dgi("9105", T("82", "0000") + T("94", "08010100")) + "~" +          // MSD: SFI 1 rec 1, nothing signed
						Dgi("9106", T("82", "2000") + T("94", "18010101")) + "~" +          // qVSDC: SFI 3 rec 1 signed
						Dgi("0301", T("70", clRec)) + "~";

		var s11 = Get(Run(Perso(f, afl: "0801010110010300", rec0203: rec0203, contactless: clSide), f.CaKey, out _), "S-11");

		Assert.True(s11.Status == CheckStatus.Pass, s11.Summary + "\n" + string.Join("\n", s11.Evidence));
		Assert.Contains(s11.Evidence, e => e.StartsWith("[ICC certificate 9F46 — signs records of 94 = 18010101 (DGI 9106) + AIP 2000 (DGI 9106), DGI 0203] VERIFIED"));
		Assert.Contains(s11.Evidence, e => e.Contains("94 = 08010100 (DGI 9105)"));
	}

	[Fact]
	public void Expired_card_fails_the_date_check()
	{
		var f = Fx.Value;
		string expired = f.Rec0101.Replace(T("5F24", "301231"), T("5F24", "200101"));
		var s07 = Get(Run(Perso(f, rec0101: expired), null, out _), "S-07");
		Assert.Equal(CheckStatus.Fail, s07.Status);
	}

	// ── fixes from the review of every certification check (2026-10-22) ──
	[Fact]
	public void Track2_expiry_that_differs_from_5F24_fails()
	{
		var f = Fx.Value;
		var ok = Get(Run(Perso(f), null, out _), "S-06");
		Assert.Contains(ok.Evidence, e => e.Contains("Track 2 expiry 3012 vs 5F24 301231 (YYMM 3012): same"));
		string other = f.Rec0101.Replace(Pan + "D3012201", Pan + "D3112201");   // track 2 says 2031-12, 5F24 says 2030-12
		var s06 = Get(Run(Perso(f, rec0101: other), null, out _), "S-06");
		Assert.Equal(CheckStatus.Fail, s06.Status);
		Assert.Contains("Track 2 expiry 3112 differs from 5F24 YYMM 3012", s06.Summary);
	}

	[Fact]
	public void An_AFL_entry_with_SFI_0_or_31_is_malformed()
	{
		var f = Fx.Value;
		var s05 = Get(Run(Perso(f, afl: "0801010100010100"), f.CaKey, out _), "S-05");   // second entry: SFI 0
		Assert.Equal(CheckStatus.Fail, s05.Status);
		Assert.Contains("SFI 0 outside 1-30", s05.Summary);
		Assert.Contains("SFI 31 outside 1-30", Get(Run(Perso(f, afl: "08010101F8010100"), f.CaKey, out _), "S-05").Summary);
	}

	[Fact]
	public void An_effective_date_equal_to_the_expiry_fails()
	{
		var f = Fx.Value;
		string same = f.Rec0101.Replace(T("5F25", "260101"), T("5F25", "301231"));
		var s07 = Get(Run(Perso(f, rec0101: same), null, out _), "S-07");
		Assert.Equal(CheckStatus.Fail, s07.Status);
		Assert.Contains("Effective date is the same as the expiry", s07.Summary);
	}

	[Fact]
	public void A_CVM_rule_with_the_RFU_bit_8_set_fails()
	{
		var f = Fx.Value;
		string bad = f.Rec0101.Replace(T("8E", "000000000000000041031F03"), T("8E", "0000000000000000C1031F03"));
		var s09 = Get(Run(Perso(f, rec0101: bad), null, out _), "S-09");
		Assert.Equal(CheckStatus.Fail, s09.Status);
		Assert.Contains(s09.Evidence, e => e.Contains("RFU bit 8 set"));
	}

	[Fact]
	public void Key_parity_is_compared_without_regard_to_letter_case()
	{
		var f = Fx.Value;
		string lower = Perso(f).Replace("800030" + string.Concat(Enumerable.Repeat("0123456789ABCDEF", 6)), "800030" + string.Concat(Enumerable.Repeat("0123456789abcdef", 6)));
		var upper = Get(Run(Perso(f), null, out _), "S-12");
		var low = Get(Run(lower, null, out _), "S-12");
		Assert.Equal(upper.Evidence.Any(e => e.Contains("odd parity")), low.Evidence.Any(e => e.Contains("odd parity")));
	}

	// ── Parser: issuer and ICC certificate breakdown (2026-12-04) ──────
	private static (List<CertificateBreakdown.Line> Lines, string Text) Breakdown(string perso, RsaPublicKey? ca)
	{
		var p = new EmvTlvParser { Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json")), CaLookup = (rid, idx) => ca };
		var nodes = p.ParseEmvData(perso);
		return (CertificateBreakdown.Build(nodes, p.Scheme, p.CaLookup), p.FormatOutput(nodes));
	}

	[Fact]
	public void The_parser_breaks_down_both_certificates_field_by_field()
	{
		var f = Fx.Value;
		var (lines, text) = Breakdown(Perso(f), f.CaKey);
		Assert.Contains(lines, l => l.Kind == CertificateBreakdown.Kind.Section && l.Label == "ISSUER PUBLIC KEY");
		Assert.Contains(lines, l => l.Kind == CertificateBreakdown.Kind.Section && l.Label.StartsWith("ICC PUBLIC KEY"));
		Assert.Contains(lines, l => l.Label == "*Issuer Identification Number:" && l.Value == "47613400");
		Assert.Contains(lines, l => l.Label == "*Certificate Format:" && l.Value == "02");
		Assert.Contains(lines, l => l.Label == "*Application PAN:" && l.Value.StartsWith(Pan));
		Assert.Equal(2, lines.Count(l => l.Kind == CertificateBreakdown.Kind.Ok && l.Label.StartsWith("-> Hash matched")));
		Assert.DoesNotContain(lines, l => l.Kind == CertificateBreakdown.Kind.Fail);
		Assert.Contains("Plaintext IPK Certificate:", text);                 // also in Copy / Save
		Assert.Contains("Input to SHA-1 Hash:", text);
		Assert.Contains("Full ICC PK Modulus:", text);
	}

	[Fact]
	public void A_record_changed_after_signing_fails_the_ICC_hash_and_a_missing_CA_key_is_said()
	{
		var f = Fx.Value;
		string edited = f.Rec0101.Replace(T("9F08", "008C"), T("9F08", "008D"));
		var (lines, _) = Breakdown(Perso(f, rec0101: edited), f.CaKey);
		Assert.Contains(lines, l => l.Kind == CertificateBreakdown.Kind.Ok && l.Label.StartsWith("-> Hash matched"));   // issuer still fine
		Assert.Contains(lines, l => l.Kind == CertificateBreakdown.Kind.Fail && l.Label.StartsWith("-> Hash MISMATCH"));
		Assert.Contains(lines, l => l.Kind == CertificateBreakdown.Kind.Fail && l.Label.Contains("static data"));

		var (none, _) = Breakdown(Perso(f), null);
		Assert.Contains(none, l => l.Kind == CertificateBreakdown.Kind.Fail && l.Label.Contains("not in the CA dictionary"));
	}

	[Fact]
	public void Data_without_an_AID_finds_the_CA_key_by_its_index()
	{
		var f = Fx.Value;
		string noAid = Perso(f).Replace(T("84", Aid), "");
		Assert.DoesNotContain(T("84", Aid), noAid);
		var p = new EmvTlvParser
		{
			Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json")),
			CaLookup = (rid, idx) => rid == "A000000003" ? f.CaKey : null       // the key is filed under Visa only
		};
		var nodes = p.ParseEmvData(noAid);
		var lines = CertificateBreakdown.Build(nodes, p.Scheme, p.CaLookup);
		Assert.Contains(lines, l => l.Label == "CA Public Key" && l.Value.StartsWith("RID A000000003"));
		Assert.DoesNotContain(lines, l => l.Kind == CertificateBreakdown.Kind.Fail);
		Assert.Equal(2, lines.Count(l => l.Kind == CertificateBreakdown.Kind.Ok && l.Label.StartsWith("-> Hash matched")));

		var none = CertificateBreakdown.Build(nodes, p.Scheme, (rid, idx) => null);
		Assert.Contains(none, l => l.Kind == CertificateBreakdown.Kind.Fail && l.Label.Contains("no AID"));
	}

	[Fact]
	public void MChip_GPO_DGI_A005_supplies_the_AIP_and_AFL_for_the_ICC_certificate()
	{
		var f = Fx.Value;
		string gpo = Dgi("9104", T("82", f.Aip) + T("94", f.Afl));
		string a005 = Perso(f).Replace(gpo, Dgi("A005", f.Aip + f.Afl));
		Assert.DoesNotContain(gpo, a005);
		var (lines, _) = Breakdown(a005, f.CaKey);
		Assert.DoesNotContain(lines, l => l.Kind == CertificateBreakdown.Kind.Fail);
		Assert.Equal(2, lines.Count(l => l.Kind == CertificateBreakdown.Kind.Ok && l.Label.StartsWith("-> Hash matched")));
	}

	[Fact]
	public void Without_an_AID_the_scheme_comes_from_the_PAN_or_9F7D()
	{
		var f = Fx.Value;
		var p = new EmvTlvParser { Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json")) };
		p.ParseEmvData(Perso(f).Replace(T("84", Aid), ""));
		Assert.Equal("Visa", p.Scheme?.Name);
		Assert.Contains("PAN BIN", p.SchemeStatus);

		Assert.Equal("MasterCard", EmvTlvParser.BinScheme("5290420000000001"));
		Assert.Equal("MasterCard", EmvTlvParser.BinScheme("2221000000000009"));
		Assert.Equal("Visa", EmvTlvParser.BinScheme("4761340000000019"));
		Assert.Equal("Amex", EmvTlvParser.BinScheme("371449635398431"));
		Assert.Equal("", EmvTlvParser.BinScheme("9999990000000000"));
	}

	[Fact]
	public void The_same_ICC_certificate_on_contact_and_contactless_is_marked_as_an_issue()
	{
		var f = Fx.Value;
		string clRec = T("5A", Pan) + T("5F24", "301231") + T("9F6C", "0000") + T("9F4A", "82");
		string copied = T("9F46", f.Cert9F46) + T("9F47", "03") + T("9F48", f.Rem9F48);       // the contact certificate, reused
		string clSide = Dgi("9105", T("82", "2000") + T("94", "1801010118020200")) + "~" + Dgi("0301", T("70", clRec)) + "~" + Dgi("0302", T("70", copied)) + "~";
		var p = new EmvTlvParser { Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json")), CaLookup = (rid, idx) => f.CaKey };
		var nodes = p.ParseEmvData(Perso(f, contactless: clSide));
		var rows = Flatten(nodes).Where(n => n.Tag == "9F46").ToList();
		Assert.Equal(2, rows.Count);
		Assert.All(rows, r => Assert.Contains("[Issue: same ICC certificate as DGI", r.Value));
		Assert.All(rows, r => Assert.True(p.RowFails(r.Value)));
		Assert.Contains(rows, r => r.Value.Contains("(contactless)"));
		Assert.Contains(rows, r => r.Value.Contains("(contact)"));
		var lines = CertificateBreakdown.Build(nodes, p.Scheme, p.CaLookup);
		Assert.Equal(2, lines.Count(l => l.Kind == CertificateBreakdown.Kind.Fail && l.Label.Contains("Same ICC certificate (9F46)")));

		// Distinct certificates are not marked.
		var ok = new EmvTlvParser { Catalog = p.Catalog }.ParseEmvData(Perso(f, contactless: ContactlessSide(f, "2000", out _)));
		Assert.DoesNotContain(Flatten(ok), n => n.Tag == "9F46" && n.Value.Contains("same ICC certificate"));
	}

	private static IEnumerable<EmvTlvParser.TlvData> Flatten(IEnumerable<EmvTlvParser.TlvData> nodes)
		=> nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));

	// ── the tab itself ───────────────────────────────────────────────────
	[Fact]
	public void Certification_tab_runs_the_checks_and_shows_the_card_image()
	{
		var f = Fx.Value;
		Exception? failure = null;
		var t = new Thread(() =>
		{
			try
			{
				using var form = new CertificationForm();
				var results = form.RunOn(Perso(f), f.CaKey, "test CA", new TestKeys());   // empty keys: nothing beyond the static checks runs
				Assert.Equal(18, results.Count);   // 13 static + 4 cryptogram + 1 transaction placeholder
				Assert.All(results.Where(r => r.Group != CertificationEngine.StaticGroup), r => Assert.Equal(CheckStatus.NotRun, r.Status));
				Assert.Equal(CheckStatus.Pass, results.Single(r => r.Id == "S-11").Status);
				Assert.NotNull(form.Image);
				Assert.Equal(Pan, form.Image!.PanDigits);

				var lv = (ListView)typeof(CertificationForm).GetField("lvResults", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
				Assert.Equal(18, lv.Items.Count);
			}
			catch (Exception ex) { failure = ex; }
		});
		t.SetApartmentState(ApartmentState.STA);
		t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	[Fact]
	public void Certification_tab_finds_the_CA_key_in_the_dictionary_by_RID_and_index()
	{
		var f = Fx.Value;
		Exception? failure = null;
		var t = new Thread(() =>
		{
			try
			{
				string user = Path.Combine(Path.GetTempPath(), "tlv_tests_" + Guid.NewGuid().ToString("N"), "ca-keys.json");
				var store = CaKeyStore.Load(Path.Combine(AppContext.BaseDirectory, "ca-keys.json"), user);
				store.Add("Visa", "A000000003", "04", f.CaMod, "03", "fixture CA");   // the card carries 8F = 04

				using var form = new CertificationForm { KeyStore = store };
				var results = form.RunOn(Perso(f), caKey: null, keys: new TestKeys());   // nothing typed for the CA
				var s11 = results.Single(r => r.Id == "S-11");
				Assert.True(s11.Status == CheckStatus.Pass, s11.Summary);
				Assert.Contains(s11.Evidence, e => e.StartsWith("CA key: dictionary: Visa index 04"));

				// Without the entry the check says exactly what is missing.
				store.Remove("A000000003", "04");
				var again = form.RunOn(Perso(f), caKey: null, keys: new TestKeys()).Single(r => r.Id == "S-11");
				Assert.Equal(CheckStatus.NotRun, again.Status);
				Assert.Contains("RID A000000003 index 04", again.Summary);
			}
			catch (Exception ex) { failure = ex; }
		});
		t.SetApartmentState(ApartmentState.STA);
		t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	// ── helpers ──────────────────────────────────────────────────────────
	private static string T(string tag, string value) => tag + HexUtilBerLength(value.Length / 2) + value;
	private static string Dgi(string code, string tlvs) => code + HexUtilBerLength(tlvs.Length / 2) + tlvs;

	// Same encoding the parser expects for DGI and TLV lengths.
	private static string HexUtilBerLength(int n) => n < 0x80 ? n.ToString("X2") : n <= 0xFF ? "81" + n.ToString("X2") : "82" + n.ToString("X4");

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

	private static string WithLuhn(string digits15)
	{
		int sum = 0; bool alt = true;
		for (int i = digits15.Length - 1; i >= 0; i--)
		{
			int d = digits15[i] - '0';
			if (alt) { d *= 2; if (d > 9) d -= 9; }
			sum += d; alt = !alt;
		}
		return digits15 + ((10 - sum % 10) % 10);
	}
}
