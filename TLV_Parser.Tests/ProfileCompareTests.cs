using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Profile Compare: a VPA Technical Report (HTML, synthetic, laid out as Visa's)
// against XEMV data and an ALU.
public class ProfileCompareTests
{
	private static string Row(string name, string tag, string category, string value) =>
		$"<tr><td>{name}</td><td class=\"text-center\"><span>{tag}</span></td><td><span>{category}</span></td><td>02</td><td></td><td>\n{value}  <br />\n[ 0000 ]</td></tr>";

	private static readonly string Vpa =
		"<table><thead><tr><th colspan=\"2\" class=\"text-left\">Technical Report for VSDC Debit - Test</th></tr></thead>" +
		"<tbody><tr><td>Profile Identifier</td><td>4000000001.v0</td></tr></tbody></table><table><tbody>" +
		Row("Application Identifier (AID)", "4F", "VSDC &amp; qVSDC", "A0 00 00 00 03 10 10") +
		Row("Application Usage Control", "9F07", "VSDC", "FF 00") +
		Row("Application Interchange Profile", "82</span><br /><span>(9115)", "qVSDC", "00 20") +
		Row("Application Interchange Profile", "82", "VSDC", "39 00") +
		Row("Issuer Action Code (Denial)", "9F0E", "VSDC", "00 10 00 00 00") +
		Row("Consecutive Transaction Counter Limit (CTCL)", "DF21 in BF56", "VSDC", "05") +
		"</tbody></table>";

	private static string T(string tag, string v) => Ber.Make(tag, v);

	// DGI 0101 record, DGI 9115 contactless GPO response, DGI 0D01 with the BF56 template.
	private static string D(string dgi, string body) => dgi + HexUtil.BerLength(body.Length / 2) + body;

	private static string Xemv(string aucValue) =>
		"XEMV" + D("0101", T("70", T("4F", "A0000000031010") + T("9F07", aucValue) + T("5A", "4761340000000019")))
		+ "~" + D("9115", T("82", "0020")) + "~" + D("9117", T("82", "3900")) + "~" + D("0D01", T("BF56", T("DF21", "05")));

	[Fact]
	public void A_vpa_technical_report_gives_each_tag_with_its_value_and_scope()
	{
		var spec = ProfileSpec.ParseVpaHtml(Vpa);
		var p = Assert.Single(spec.Profiles);
		Assert.Equal("VPA 4000000001.v0", p.Name);
		Assert.Equal(6, p.Entries.Count);
		Assert.Equal("A0000000031010", p.Entries[0].Expected);
		Assert.Equal("9115", p.Entries[2].DgiHint);
		Assert.Equal("BF56", p.Entries[5].ParentHint);
		Assert.Equal("DF21", p.Entries[5].Tag);
	}

	[Fact]
	public void Xemv_data_is_compared_tag_by_tag_with_the_dgi_it_sits_in()
	{
		var profile = ProfileSpec.ParseVpaHtml(Vpa).Profiles[0];
		var card = ProfileComparer.FromXemv(Xemv("FF80"), new EmvTlvParser());
		var rows = ProfileComparer.Compare(profile, card);

		var aid = rows.First(r => r.Tag == "4F");
		Assert.Equal(CompareVerdict.Match, aid.Verdict);
		Assert.Equal("DGI 0101", aid.Location);

		var auc = rows.First(r => r.Tag == "9F07");
		Assert.Equal(CompareVerdict.Mismatch, auc.Verdict);
		Assert.Equal("FF00", auc.Expected);
		Assert.Equal("FF80", auc.Actual);

		// Two AIPs: each profile row matches the one in its own DGI.
		var aips = rows.Where(r => r.Tag == "82").ToList();
		Assert.All(aips, r => Assert.Equal(CompareVerdict.Match, r.Verdict));
		Assert.Equal("DGI 9115", aips[0].Location);

		Assert.Equal(CompareVerdict.Missing, rows.First(r => r.Tag == "9F0E").Verdict);
		Assert.Equal(CompareVerdict.Match, rows.First(r => r.Tag == "DF21").Verdict);

		// The PAN is not in the profile: shown as extra, masked.
		var pan = rows.First(r => r.Tag == "5A");
		Assert.Equal(CompareVerdict.Extra, pan.Verdict);
		Assert.Equal("47613400XXXX0019", pan.Actual);
	}

	[Fact]
	public void An_alu_is_compared_from_its_records_dir_and_fci()
	{
		Assert.True(AluFile.TryParse(AluTests.Build(), out var alu, out _));
		var spec = ProfileSpec.ParseVpaHtml(Vpa);
		var rows = ProfileComparer.Compare(spec.Profiles[0], ProfileComparer.FromAlu(alu, null));
		Assert.Equal(CompareVerdict.Match, rows.First(r => r.Tag == "4F").Verdict);
		Assert.Equal("DIR", rows.First(r => r.Tag == "4F").Location);
		var auc = rows.First(r => r.Tag == "9F07");
		Assert.Equal(CompareVerdict.Match, auc.Verdict);
		Assert.StartsWith("Record", auc.Location);
		Assert.DoesNotContain(rows, r => r.Actual.Contains("4761340000000019"));
	}

	[Fact]
	public void A_business_report_without_a_tag_table_is_refused()
	{
		string path = Path.Combine(Path.GetTempPath(), $"vpa_{Guid.NewGuid():N}.html");
		File.WriteAllText(path, "<table><tr><td>VIS Version</td><td></td><td>1.6.3</td></tr></table>");
		try { Assert.Throws<FormatException>(() => ProfileSpec.Load(path)); }
		finally { File.Delete(path); }
	}
}
