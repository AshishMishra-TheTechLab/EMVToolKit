using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Parser: a failed row is highlighted whole; a Maal AFL with 5-byte entries
// ending in 80 is valid; the same AFL on contact and contactless is an issue.
public class ParserAflAndRowTests
{
	private static string T(string tag, string v) => Ber.Make(tag, v);
	private static string D(string dgi, string v) => dgi + (v.Length / 2).ToString("X2") + v;
	private static EmvTlvParser Parser() => new() { Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json")) };

	[Fact]
	public void A_Maal_AFL_with_a_flag_80_after_each_entry_is_valid()
	{
		var p = Parser();
		p.UseScheme(p.Catalog.FindByName("Maal"));
		string d = p.Describe("94", "08010201801802050080");
		Assert.DoesNotContain("Invalid AFL", d);
		Assert.Contains("SFI 1: records 1-2", d);
		Assert.Contains("SFI 3: records 2-5", d);
		Assert.Contains("(Maal flag 80)", d);

		var visa = Parser();
		visa.UseScheme(visa.Catalog.FindByName("Visa"));
		Assert.Contains("[Invalid AFL]", visa.Describe("94", "08010201801802050080"));   // other schemes: still 4-byte entries
		Assert.DoesNotContain("Invalid", visa.Describe("94", "0801020018020500"));
	}

	[Fact]
	public void The_same_AFL_on_contact_and_contactless_is_an_issue_on_both_rows()
	{
		string afl = "0801020018020500";
		var p = Parser();
		var nodes = p.ParseEmvData("XEMV" + D("9102", T("84", "A0000000031010")) + "~" + D("9104", T("82", "3900") + T("94", afl)) + "~" + D("9115", T("82", "0020") + T("94", afl)));
		var rows = Flatten(nodes).Where(n => n.Tag == "94").ToList();
		Assert.Equal(2, rows.Count);
		Assert.All(rows, r => Assert.Contains("[Issue: same AFL as tag 94 in DGI", r.Value));
		Assert.All(rows, r => Assert.True(p.RowFails(r.Value)));

		var q = Parser();
		var ok = q.ParseEmvData("XEMV" + D("9102", T("84", "A0000000031010")) + "~" + D("9104", T("82", "3900") + T("94", afl)) + "~" + D("9115", T("82", "0020") + T("94", "1801010018020300")));
		Assert.All(Flatten(ok).Where(n => n.Tag == "94"), r => Assert.False(q.RowFails(r.Value)));
	}

	[Fact]
	public void A_failed_row_is_highlighted_across_its_whole_width()
	{
		var p = Parser();
		var nodes = p.ParseEmvData("XEMV" + D("0101", T("70", T("5A", "4761340000000018") + T("5F28", "0784"))));   // PAN fails Luhn
		using var rtb = new RichTextBox();
		p.FormatOutputColored(rtb, nodes);
		string text = rtb.Text;
		int bad = text.IndexOf("Tag:   5A", StringComparison.Ordinal), good = text.IndexOf("Tag: 5F28", StringComparison.Ordinal);
		Assert.True(bad > 0 && good > 0);
		rtb.Select(bad, 1);
		Assert.Equal(Theme.Bg(Theme.Status.Fail).ToArgb(), rtb.SelectionBackColor.ToArgb());   // the tag column too, not only the state
		rtb.Select(good, 1);
		Assert.NotEqual(Theme.Bg(Theme.Status.Fail).ToArgb(), rtb.SelectionBackColor.ToArgb());
	}

	private static IEnumerable<EmvTlvParser.TlvData> Flatten(IEnumerable<EmvTlvParser.TlvData> list) =>
		list.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));
}
