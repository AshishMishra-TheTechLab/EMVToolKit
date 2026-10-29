using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Phase 2: the cryptogram checks on a synthetic card whose DGI 8000 holds keys
// derived from a known test IMK, and whose track 2 carries the right iCVV.
public class CryptogramChecksTests
{
	private const string Pan = "4761340000000019", Psn = "01";
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private const string OtherImk = "FEDCBA98765432100123456789ABCDEF";
	private const string VisaTestCvk = "B3D338CE5BB3DA89B3A27664E9EA9494";

	private static string T(string tag, string v) => tag + L(v.Length / 2) + v;
	private static string D(string dgi, string v) => dgi + L(v.Length / 2) + v;
	private static string L(int n) => n < 0x80 ? n.ToString("X2") : n <= 0xFF ? "81" + n.ToString("X2") : "82" + n.ToString("X4");

	// Track 2 discretionary data: PVKI 1, PVV 0000, then the 3-digit CVV field.
	private static string Track2(string cvvField) =>
		Pan + "D" + "3012" + "201" + "1" + "0000" + cvvField + "0000FF";

	private static string Perso(string dgi8000, string cvvField = "312", string? dgi8001 = null)
	{
		string rec1 = T("5A", Pan) + T("5F24", "301231") + T("5F34", Psn) + T("57", Track2(cvvField)) + T("5F30", "0201") +
			T("5F28", "0784") + T("9F42", "0784") + T("8C", "9F02069F3704") + T("8E", "000000000000000041031F03") +
			T("9F0D", "0000000000") + T("9F0E", "0000000000") + T("9F0F", "0000000000");
		string fci = T("84", "A0000000031010");
		string gpo = T("82", "1800") + T("94", "08010100");
		return "XEMV" + D("9102", fci) + "~" + D("9104", gpo) + "~" + D("0101", T("70", rec1)) + "~" +
			"800030" + dgi8000 + (dgi8001 == null ? "" : "~800130" + dgi8001);
	}

	private static string DerivedKeys(string imk) => string.Concat(Enumerable.Repeat(EmvCrypto.DeriveMasterKey(Pan, Psn, imk), 3));

	private static TestKeys Keys(string imk = Imk, string cvn = "18", bool cvk = true) =>
		TestKeys.Parse($"IMK_AC = {imk}\nCVN = {cvn}\n" + (cvk ? $"CVK = {VisaTestCvk}\n" : ""));

	private static List<CheckResult> Run(string perso, TestKeys? keys)
	{
		var p = new EmvTlvParser
		{
			Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json"))
		};
		var img = CardImage.Build(p.ParseEmvData(perso), p.Scheme);
		return CertificationEngine.RunCryptogram(img, new CertificationOptions { Keys = keys });
	}

	private static CheckResult Get(List<CheckResult> r, string id) => r.Single(x => x.Id == id);

	[Fact]
	public void Correct_keys_pass_every_cryptogram_check()
	{
		var r = Run(Perso(DerivedKeys(Imk), dgi8001: DerivedKeys(Imk)), Keys());

		Assert.Equal(4, r.Count);
		foreach (var c in r)
			Assert.True(c.Status == CheckStatus.Pass, $"{c.Id}: {c.Summary}\n{string.Join("\n", c.Evidence)}");
		Assert.Contains(Get(r, "K-01").Evidence, e => e.StartsWith("8001 (contactless) UDK-AC") && e.EndsWith("OK"));
		Assert.Contains(Get(r, "K-02").Evidence, e => e.StartsWith("ARPC method 1"));
		Assert.Contains(Get(r, "K-04").Evidence, e => e.Contains("computed 312"));
	}

	[Fact]
	public void Without_a_key_file_every_cryptogram_check_is_not_run()
	{
		var r = Run(Perso(DerivedKeys(Imk)), null);
		Assert.All(r, c => Assert.Equal(CheckStatus.NotRun, c.Status));
	}

	[Fact]
	public void Wrong_IMK_fails_key_derivation_and_the_reference_ARQC()
	{
		var r = Run(Perso(DerivedKeys(Imk)), Keys(imk: OtherImk));

		Assert.Equal(CheckStatus.Fail, Get(r, "K-01").Status);
		Assert.Contains(Get(r, "K-01").Evidence, e => e.Contains("UDK-AC") && e.EndsWith("MISMATCH"));
		Assert.Equal(CheckStatus.Fail, Get(r, "K-02").Status);
		Assert.Contains("host would reject", Get(r, "K-02").Summary);
		Assert.Equal(CheckStatus.Fail, Get(r, "K-03").Status);
		Assert.Equal(CheckStatus.Pass, Get(r, "K-04").Status);   // the CVK is unaffected
	}

	[Fact]
	public void A_single_wrong_UDK_half_is_named()
	{
		string keys = DerivedKeys(Imk);
		string tampered = keys.Substring(0, 64) + "00112233445566778899AABBCCDDEEFF";   // UDK-ENC replaced
		var r = Run(Perso(tampered), Keys());

		var k01 = Get(r, "K-01");
		Assert.Equal(CheckStatus.Fail, k01.Status);
		Assert.Contains("UDK-ENC differs", k01.Summary);
		Assert.DoesNotContain("UDK-AC differs", k01.Summary);
		Assert.Equal(CheckStatus.Pass, Get(r, "K-02").Status);   // AC key still right
		Assert.Equal(CheckStatus.Fail, Get(r, "K-03").Status);   // ENC key wrong
	}

	[Theory]
	[InlineData("10")]
	[InlineData("18")]
	[InlineData("CSK")]
	[InlineData("MCHIP")]
	public void Reference_ARQC_agrees_for_every_cryptogram_method(string cvn)
	{
		var k02 = Get(Run(Perso(DerivedKeys(Imk)), Keys(cvn: cvn)), "K-02");
		Assert.True(k02.Status == CheckStatus.Pass, k02.Summary);
		Assert.Contains(k02.Evidence, e => e.StartsWith("Method: " + EmvCrypto.MethodName(EmvCrypto.ParseMethod(cvn))));
	}

	[Fact]
	public void Track2_with_magstripe_CVV1_instead_of_iCVV_is_a_warning()
	{
		var k04 = Get(Run(Perso(DerivedKeys(Imk), cvvField: "933"), Keys()), "K-04");   // 933 = CVV1 for service code 201
		Assert.Equal(CheckStatus.Warn, k04.Status);
		Assert.Contains("magnetic-stripe CVV1", k04.Summary);
	}

	[Fact]
	public void Track2_with_an_unrelated_CVV_fails()
	{
		var k04 = Get(Run(Perso(DerivedKeys(Imk), cvvField: "000"), Keys()), "K-04");
		Assert.Equal(CheckStatus.Fail, k04.Status);
	}

	[Fact]
	public void Static_key_data_check_reports_structure_and_KCVs()
	{
		var p = new EmvTlvParser
		{
			Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json"))
		};
		var img = CardImage.Build(p.ParseEmvData(Perso(DerivedKeys(Imk))), p.Scheme);
		var s12 = CertificationEngine.RunStatic(img, new CertificationOptions()).Single(c => c.Id == "S-12");
		Assert.Equal(CheckStatus.Pass, s12.Status);
		Assert.Contains(s12.Evidence, e => e.StartsWith("KCVs: AC"));
	}

	[Fact]
	public void Certification_tab_rejects_a_badly_typed_key_before_running()
	{
		Exception? failure = null;
		var t = new Thread(() =>
		{
			try
			{
				using var form = new CertificationForm();
				var ex = Assert.Throws<InvalidOperationException>(() =>
					form.RunOn(Perso(DerivedKeys(Imk)), keys: new TestKeys { ImkAc = "0123", ImkSmi = "0123", ImkSmc = "0123" }));
				Assert.Contains("IMK-AC must be 32 or 48 hex characters", ex.Message);
			}
			catch (Exception ex) { failure = ex; }
		});
		t.SetApartmentState(ApartmentState.STA);
		t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	[Fact]
	public void Certification_tab_runs_the_cryptogram_group_when_keys_are_given()
	{
		Exception? failure = null;
		var t = new Thread(() =>
		{
			try
			{
				using var form = new CertificationForm();
				var results = form.RunOn(Perso(DerivedKeys(Imk)), keys: Keys());
				Assert.Equal(13 + 4 + 10, results.Count);   // static + cryptogram + simulated transactions
				Assert.Equal(EmvCrypto.AcMethod.VisaCvn18, form.MethodUsed);   // chosen from the detected scheme
				Assert.Equal(4, results.Count(r => r.Group == CertificationEngine.CryptoGroup));
				Assert.All(results.Where(r => r.Group == CertificationEngine.CryptoGroup), r => Assert.Equal(CheckStatus.Pass, r.Status));
			}
			catch (Exception ex) { failure = ex; }
		});
		t.SetApartmentState(ApartmentState.STA);
		t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}
}

public class CvcOffsetTests
{
	private const string Pan = "4761340000000019";
	private const string VisaTestCvk = "B3D338CE5BB3DA89B3A27664E9EA9494";
	private static string T(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;
	private static string D(string code, string tlvs) => code + HexUtil.BerLength(tlvs.Length / 2) + tlvs;

	// 312 is the iCVV for this PAN / expiry under the Visa test CVK; here the
	// discretionary data puts it first, then PVKI and PVV, unlike the Visa layout.
	private static string Perso(string disc)
	{
		string rec1 = T("5A", Pan) + T("5F24", "301231") + T("5F34", "01") + T("57", Pan + "D" + "3012" + "201" + disc + "F") + T("5F30", "0201");
		return "XEMV" + D("9102", T("84", "A0000000031010")) + "~" + D("9104", T("82", "1800") + T("94", "08010100")) + "~" + D("0101", T("70", rec1));
	}

	private static CheckResult K04(string disc, string keyLines)
	{
		var p = new EmvTlvParser { Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json")) };
		var img = CardImage.Build(p.ParseEmvData(Perso(disc)), p.Scheme);
		return CertificationEngine.RunAll(img, new CertificationOptions { Keys = TestKeys.Parse(keyLines) }).Single(r => r.Id == "K-04");
	}

	[Fact]
	public void The_given_CVC_offset_is_used()
	{
		var r = K04("3121000012345", $"CVK = {VisaTestCvk}\nCVC_OFFSET = 0");
		Assert.Equal(CheckStatus.Pass, r.Status);
		Assert.Contains("offset 0", r.Summary);
	}

	[Fact]
	public void A_wrong_offset_fails_and_names_the_field_it_looked_at()
	{
		var r = K04("3121000012345", $"CVK = {VisaTestCvk}\nCVC_OFFSET = 5");
		Assert.Equal(CheckStatus.Fail, r.Status);
		Assert.Contains("offset 5 (000)", r.Summary);
	}

	[Fact]
	public void Without_an_offset_the_discretionary_data_is_searched_and_the_offset_reported()
	{
		var r = K04("1000031200000", $"CVK = {VisaTestCvk}");
		Assert.Equal(CheckStatus.Pass, r.Status);
		Assert.Contains("offset 5", r.Summary);
		Assert.Contains("found by search", r.Summary);
	}

	[Fact]
	public void Parser_shows_track_2_as_PAN_separator_expiry_service_code_and_discretionary_data()
	{
		var p = new EmvTlvParser { Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json")) };
		var parsed = p.ParseEmvData(Perso("1000031200000"));
		string text = p.FormatOutput(parsed);
		Assert.Contains("Separator: D, Expiry: 12/30 (MM/YY), Service Code: 201 (international interchange, use the chip where possible; normal authorisation; no restrictions), Discretionary Data: 1000031200000, Padding: F", text);
		Assert.DoesNotContain("PVKI", text);
	}
}
