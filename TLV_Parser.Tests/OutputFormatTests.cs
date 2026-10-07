using System.IO;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Output layout: one "DGI: xxxx, Length: yy" header per record, then the
// record's tags indented with tabs (one tab per nesting level, starting at 1).
// Input is FCI / AIP / AFL data only: no PAN, no keys.
public class OutputFormatTests
{
	private const string Fci9102 =
		"500A566973612044656269748701025F2D04656E61729F1101019F120A56697361204465626974BF0C089F5A056007840784";

	private const string Input =
		"XEMV" +
		"910234A532" + Fci9102 +
		"~91041A" + "82023900" + "9414" + "0801010010010200100405001801010118020200";

	private static string[] Format()
	{
		var p = new EmvTlvParser
		{
			Catalog = TagCatalog.Load(
				Path.Combine(AppContext.BaseDirectory, "TagCatalog"),
				Path.Combine(AppContext.BaseDirectory, "schemes.json"))
		};
		string text = p.FormatOutput(p.ParseEmvData(Input));
		return text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
	}

	[Fact]
	public void Section_header_comes_first()
	{
		Assert.Equal("XEMV", Format()[0]);
	}

	[Fact]
	public void Each_DGI_gets_one_header_line_with_its_length()
	{
		var lines = Format();

		Assert.Equal("DGI: 9102, Length: 34", lines[1]);
		Assert.Single(lines, l => l == "DGI: 9102, Length: 34");
		Assert.Single(lines, l => l == "DGI: 9104, Length: 1A");
	}

	[Fact]
	public void Tags_are_tab_indented_one_level_below_the_DGI_header()
	{
		var lines = Format();

		Assert.StartsWith(
			"\tDGI: 9102, Tag:   A5, Tag Name: FCI Proprietary Template, Length: 32, Value: " + Fci9102,
			lines[2]);
		Assert.Equal(
			"\t\tDGI: 9102, Tag:   50, Tag Name: Application Label, Length: 0A, Value: 56697361204465626974  -->  Visa Debit",
			lines[3]);
	}

	[Fact]
	public void Nested_templates_add_one_tab_per_level()
	{
		var lines = Format();

		Assert.Contains(
			"\t\tDGI: 9102, Tag: BF0C, Tag Name: FCI Issuer Discretionary Data, Length: 08, Value: 9F5A056007840784",
			lines);
		Assert.Contains(
			"\t\t\tDGI: 9102, Tag: 9F5A, Tag Name: Application Program Identifier (Program ID), Length: 05, Value: 6007840784",
			lines);
	}

	[Fact]
	public void DGI_without_a_template_lists_its_tags_directly_under_the_header()
	{
		var lines = Format().ToList();
		int header = lines.IndexOf("DGI: 9104, Length: 1A");

		Assert.StartsWith("\tDGI: 9104, Tag:   82, Tag Name: Application Interchange Profile (AIP), Length: 02, Value: 3900  -->  ", lines[header + 1]);
		Assert.StartsWith(
			"\tDGI: 9104, Tag:   94, Tag Name: Application File Locator, Length: 14, Value: 0801010010010200100405001801010118020200  -->  SFI 1: ",
			lines[header + 2]);
	}
}
