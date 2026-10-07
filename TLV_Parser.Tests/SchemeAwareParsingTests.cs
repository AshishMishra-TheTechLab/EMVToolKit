using System.IO;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// All inputs are synthetic perso fragments: DGI + 1-byte length + TLVs.
// AIDs use only the public scheme RID plus a dummy PIX; no card data.
public class SchemeAwareParsingTests
{
	private const string MaalAid = "0101094F07A0000009410010";      // 4F 07 A000000941 0010
	private const string MastercardAid = "0101094F07A0000000041010"; // 4F 07 A000000004 1010
	private const string JaywanAid = "0101094F07A0000009121010";     // 4F 07 A000000912 1010
	private const string VisaDfName = "0101098407A0000000031010";    // 84 07 A000000003 1010
	private const string TagC8 = "020104C8020784";                   // C8 02 0784
	private const string TagExpiry = "0101065F2403261231";           // 5F24 03 261231

	private static EmvTlvParser NewParser() => new EmvTlvParser
	{
		Catalog = TagCatalog.Load(
			Path.Combine(AppContext.BaseDirectory, "TagCatalog"),
			Path.Combine(AppContext.BaseDirectory, "schemes.json"))
	};

	private static EmvTlvParser.TlvData Find(List<EmvTlvParser.TlvData> items, string tag)
	{
		foreach (var i in items)
		{
			if (i.Tag == tag) return i;
			var c = Find(i.Children, tag);
			if (c != null) return c;
		}
		return null!;
	}

	[Fact]
	public void Catalogue_loads_every_scheme_bound_in_schemes_json()
	{
		var cat = NewParser().Catalog;

		Assert.Null(cat.CommonLoadError);
		Assert.Contains(cat.Schemes, s => s.Name == "Maal");
		Assert.All(cat.Schemes, s => Assert.Null(s.LoadError));
	}

	[Theory]
	[InlineData("A0000000031010", "Visa")]
	[InlineData("A0000000041010", "MasterCard")]
	[InlineData("A0000009410010", "Maal")]
	[InlineData("A0000009121010", "Jaywan")]
	[InlineData("A0000008841010", "Himyan")]
	[InlineData("A0000003330101", "UnionPay")]
	public void FindByAid_matches_rid_prefix(string aid, string expected)
	{
		var cat = NewParser().Catalog;
		Assert.Equal(expected, cat.FindByAid(aid)?.Name);
	}

	[Fact]
	public void Maal_is_auto_detected_and_C8_is_Default_TTPI()
	{
		var p = NewParser();
		var items = p.ParseEmvData(MaalAid + "~" + TagC8);

		Assert.Equal("Maal", p.Scheme?.Name);
		Assert.Contains("auto from 4F", p.SchemeStatus);

		var c8 = Find(items, "C8");
		Assert.Equal("Default TTPI", c8.TagName);
		// TTPI is a bitmap for Maal: must not be decoded as a country code.
		Assert.Equal("0784", c8.Value);
	}

	[Fact]
	public void MasterCard_is_auto_detected_and_C8_is_CRM_Country_Code_decoded()
	{
		var p = NewParser();
		var items = p.ParseEmvData(MastercardAid + "~" + TagC8);

		Assert.Equal("MasterCard", p.Scheme?.Name);

		var c8 = Find(items, "C8");
		Assert.Equal("CRM Country Code", c8.TagName);
		Assert.Contains("-->", c8.Value);
		Assert.Contains("United Arab Emirates", c8.Value);
	}

	[Fact]
	public void Scheme_is_detected_from_tag_84_when_4F_is_absent()
	{
		var p = NewParser();
		p.ParseEmvData(VisaDfName);

		Assert.Equal("Visa", p.Scheme?.Name);
		Assert.Contains("auto from 84", p.SchemeStatus);
	}

	[Fact]
	public void Without_AID_proprietary_tags_are_not_given_another_schemes_name()
	{
		var p = NewParser();
		var items = p.ParseEmvData(TagC8);

		Assert.Null(p.Scheme);
		var c8 = Find(items, "C8");
		Assert.Equal("Scheme-specific (scheme not detected)", c8.TagName);
		Assert.Equal("0784", c8.Value);
	}

	[Fact]
	public void Scheme_with_empty_catalogue_never_borrows_names_or_decoding()
	{
		var p = NewParser();
		var items = p.ParseEmvData(JaywanAid + "~" + TagC8);

		Assert.Equal("Jaywan", p.Scheme?.Name);
		var c8 = Find(items, "C8");
		Assert.Equal("Scheme-specific (Jaywan, unnamed)", c8.TagName);
		Assert.Equal("0784", c8.Value);
	}

	[Fact]
	public void Forced_scheme_overrides_auto_detection()
	{
		var p = NewParser();
		p.ForcedSchemeName = "MasterCard";
		var items = p.ParseEmvData(MaalAid + "~" + TagC8);

		Assert.Equal("MasterCard", p.Scheme?.Name);
		Assert.Contains("manual", p.SchemeStatus);
		Assert.Equal("CRM Country Code", Find(items, "C8").TagName);
	}

	[Fact]
	public void Standard_tags_resolve_and_decode_for_every_scheme()
	{
		foreach (var aid in new[] { MaalAid, MastercardAid, JaywanAid, "" })
		{
			var p = NewParser();
			string input = aid.Length > 0 ? aid + "~" + TagExpiry : TagExpiry;
			var items = p.ParseEmvData(input);

			var exp = Find(items, "5F24");
			Assert.Equal("Application Expiration Date", exp.TagName);
			Assert.Contains("31/12/26", exp.Value);
		}
	}

	[Fact]
	public void Standard_tag_spelling_from_scheme_file_wins_over_common()
	{
		var p = NewParser();
		// 8E 0A + 10-byte CVM list (X=0, Y=0, one rule: no CVM / always)
		var items = p.ParseEmvData(MaalAid + "~02010C8E0A00000000000000001F00");

		Assert.Equal("Cardholder Verification Method List", Find(items, "8E").TagName);
	}
}
