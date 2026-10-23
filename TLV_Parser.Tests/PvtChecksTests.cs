using TLV_Parser;
using Xunit;
using Xunit.Abstractions;

namespace TLV_Parser.Tests;

// The personalisation-validation checks (Fime PVT "Generic Tests" catalogue)
// computed from the scripted test cards. Synthetic keys, test BIN.
public class PvtChecksTests
{
	private readonly ITestOutputHelper _out;
	public PvtChecksTests(ITestOutputHelper o) { _out = o; }

	private void Dump(IEnumerable<PvtCheck> checks)
	{
		foreach (var c in checks) { _out.WriteLine($"[{c.Status}] {c.Id} — {c.Description}"); foreach (var l in c.Lines) _out.WriteLine("      " + l); }
	}

	[Fact]
	public void ContactCdaCard_RunsTheWholeCatalogueWithNoFailures()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		Dump(t.Read.Checks);
		Assert.True(t.Read.Checks.Count > 100, "catalogue should be large");
		var fails = t.Read.Checks.Where(c => c.Status == PvtStatus.Fail).Select(c => c.Id + ": " + c.Summary).ToList();
		Assert.True(fails.Count == 0, string.Join("\n", fails));
		Assert.Contains(t.Read.Checks, c => c.Id == "IssuerPublicKeyCertificate 001" && c.Status == PvtStatus.Pass);
		Assert.Contains(t.Read.Checks, c => c.Id == "ICCPublicKeyCertificate 001" && c.Status == PvtStatus.Pass);
		Assert.Contains(t.Read.Checks, c => c.Id == "CDA Decipher SignedDynamicData 001" && c.Status == PvtStatus.Pass);
		Assert.Contains(t.Read.Checks, c => c.Id == "Check AC Key" && c.Status == PvtStatus.Pass);
		Assert.Contains(t.Read.Checks, c => c.Id == "GPO 001" && c.Status == PvtStatus.Pass);
		Assert.Contains(t.Read.Checks, c => c.Id == "R 5A 002" && c.Status == PvtStatus.Pass);
	}

	[Fact]
	public void ReadOnly_MarksKeyDependentChecksNotApplicable()
	{
		var r = CdaAndLogTestsAccess.ReadOnly();
		Assert.DoesNotContain(r.Checks, c => c.Id == "Check AC Key");                      // no transaction: not a case of this run
		Assert.DoesNotContain(r.Checks, c => c.Id == "CDA Decipher SignedDynamicData 001");
		Assert.DoesNotContain(r.Checks, c => c.Group.StartsWith("Magstripe"));
		Assert.Contains(r.Checks, c => c.Id == "IssuerPublicKeyCertificate 001" && c.Group == "Contact · Cryptography");
		Assert.DoesNotContain(r.Checks, c => c.Status == PvtStatus.Fail);
	}

	[Fact]
	public void ContactlessCard_ChecksRunAfterOda()
	{
		var t = ContactlessAndOdaTestsAccess.RunOda();
		Dump(t.Read.Checks);
		var fails = t.Read.Checks.Where(c => c.Status == PvtStatus.Fail).Select(c => c.Id + ": " + c.Summary).ToList();
		Assert.True(fails.Count == 0, string.Join("\n", fails));
		Assert.Contains(t.Read.Checks, c => c.Id == "PSE FCI 030" && c.Status == PvtStatus.Pass);   // PPSE name
	}

	[Fact]
	public void A_failed_check_fails_the_report_verdict_and_is_detailed_in_the_document()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		Assert.Equal("PASS", TransactionReport.Verdict(t.Read));
		var bad = new PvtCheck { Id = "TEST 999", Group = "Rules", Description = "The issuer action codes do not conflict", Status = PvtStatus.Fail };
		bad.Lines.Add("✘ IAC-Denial shares bits with IAC-Online or IAC-Default.");
		t.Read.Checks.Add(bad);
		Assert.Equal("FAIL", TransactionReport.Verdict(t.Read));

		byte[] docx = TransactionReport.Build(t.Read, t, "TRANSACTION APPROVED", new ReadOptions(), null);
		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docx));
		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		string xml = reader.ReadToEnd();
		Assert.Contains(">Validation checks<", xml);
		Assert.Contains(">Validation check details<", xml);
		Assert.DoesNotContain("validation check TEST 999", xml);                   // the verdict section says FAIL only
		Assert.Contains("IAC-Denial shares bits with IAC-Online or IAC-Default.", xml);
		int row = xml.IndexOf(">TEST 999<", StringComparison.Ordinal);
		Assert.True(row > 0);
		Assert.True(xml.Substring(row, 900).Contains("FCD7D7"), xml.Substring(Math.Max(0, row - 600), 1500));   // the failed row is shaded red
		Assert.Contains(">FAIL<", xml);
	}

	[Fact]
	public void The_card_reader_tab_lists_the_checks_and_fails_the_banner_on_a_failed_check()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		using var form = new CardReaderForm();
		form.Show(t.Read, t);
		Assert.Equal(t.Read.Checks.Count, form.ShownChecks.Count);
		Assert.StartsWith("TRANSACTION", form.VerdictText);
		form.SelectResultsView(1);
		Assert.Equal(1, form.ResultsView);
		Assert.True(form.ValidationChecksVisible);
		Assert.False(form.TransactionFlowVisible);

		var bad = new PvtCheck { Id = "GPO 011", Group = "GPO", Description = "All RFU bits of the AIP are zero", Status = PvtStatus.Fail };
		bad.Lines.Add("✘ RFU bits set: byte 1 80, byte 2 00.");
		t.Read.Checks.Add(bad);
		form.Show(t.Read, t);
		Assert.StartsWith("VALIDATION FAILED", form.VerdictText);
		Assert.DoesNotContain("TRANSACTION APPROVED", form.VerdictText);
		Assert.Contains("1 validation check FAILED", form.VerdictText);
		Assert.True(form.ValidationChecksVisible);
	}
}
