using System.Text;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The report as PDF (rendered from the same document as the .docx), the
// glossary, and the PASS / FAIL-only verdict section.
public class ReportPdfTests
{
	private static string Xml(byte[] docx)
	{
		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docx));
		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		return reader.ReadToEnd();
	}

	[Fact]
	public void The_report_renders_to_a_well_formed_multi_page_PDF_with_embedded_fonts_and_links()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		byte[] pdf = TransactionReport.BuildPdf(t.Read, t, "TRANSACTION APPROVED", new ReadOptions(), new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk });
		string s = Encoding.Latin1.GetString(pdf);
		Assert.StartsWith("%PDF-1.7", s);
		Assert.EndsWith("%%EOF\n", s);
		Assert.Contains("/Type /Catalog", s);
		Assert.Contains("/Subtype /CIDFontType2", s);
		Assert.Contains("/FontFile2", s);
		Assert.Contains("/ToUnicode", s);
		Assert.Contains("/Subtype /Link", s);                         // results table → details
		int pages = System.Text.RegularExpressions.Regex.Matches(s, @"/Type /Page\b").Count;
		Assert.True(pages >= 4, $"{pages} pages");
		// xref offsets point at the objects they name
		int xref = int.Parse(s.Substring(s.LastIndexOf("startxref") + 10).Split('\n')[0]);
		Assert.StartsWith("xref", s.Substring(xref));
		var entries = s.Substring(xref).Split('\n').Skip(3).TakeWhile(l => l.EndsWith(" n ")).ToList();
		for (int i = 0; i < entries.Count; i++) Assert.StartsWith($"{i + 1} 0 obj", s.Substring(int.Parse(entries[i].Substring(0, 10))));
		Assert.True(pdf.Length < 2_000_000, $"{pdf.Length} bytes: fonts are subset");
	}

	[Fact]
	public void The_PDF_text_carries_the_masked_PAN_and_never_the_full_one()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		string xml = TransactionReport.BuildDocumentXml(t.Read, t, "x", new ReadOptions(), null);
		Assert.Contains("4761 3400 XXXX 0019", xml);
		Assert.DoesNotContain("4761340000000019", xml);   // the PDF is drawn from this XML, so it cannot carry the PAN either
	}

	[Fact]
	public void The_report_ends_with_a_glossary_of_the_abbreviations_it_uses()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		string xml = Xml(TransactionReport.Build(t.Read, t, "x", new ReadOptions(), null));
		int g = xml.IndexOf(">Glossary<", StringComparison.Ordinal);
		Assert.True(g > 0);
		string tail = xml.Substring(g);
		Assert.Contains(">ARQC<", tail);
		Assert.Contains(">PAN<", tail);
		Assert.Contains("Application Transaction Counter", tail);
		Assert.DoesNotContain(">KMC<", tail);              // not used in this report
		Assert.Contains(Glossary.Terms, x => x.Term == "KMC");
	}

	[Fact]
	public void The_verdict_section_is_PASS_or_FAIL_only()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		string xml = Xml(TransactionReport.Build(t.Read, t, "TRANSACTION APPROVED — ARQC verified", new ReadOptions(), null));
		int heading = xml.IndexOf(">Verdict<", StringComparison.Ordinal);
		string section = xml.Substring(heading, xml.IndexOf(">Terminal Details<", heading, StringComparison.Ordinal) - heading);
		Assert.Contains(">PASS<", section);
		Assert.DoesNotContain("ARQC", section);
		Assert.DoesNotContain("stages:", section);
	}

	[Fact]
	public void The_tool_alert_replaces_message_boxes_with_the_same_buttons()
	{
		using var yesNo = AlertForm.Create("CA key", "Remove this key?", null, AlertKind.Question, System.Windows.Forms.MessageBoxButtons.YesNo);
		Assert.Equal(new[] { "Yes", "No" }, yesNo.ButtonTexts);
		var (m, d) = Msg.Split("Could not save files:\n\nAccess denied.");
		Assert.Equal("Could not save files:", m);
		Assert.Equal("Access denied.", d);
		Assert.Equal(("One line", (string?)null), Msg.Split("One line"));
	}
}
