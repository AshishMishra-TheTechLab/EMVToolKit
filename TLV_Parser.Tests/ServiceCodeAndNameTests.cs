using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The service code (5F30, and inside track 2) explained per ISO/IEC 7813, and
// the cardholder name (5F20) checked for exactly one slash, in the Parser and
// therefore in the ALU Viewer, which uses the Parser's decoding.
public class ServiceCodeAndNameTests
{
	private static string Ascii(string s) => HexUtil.Hex(System.Text.Encoding.ASCII.GetBytes(s));
	private static string Describe(string tag, string value) => new EmvTlvParser().Describe(tag, value);

	[Theory]
	[InlineData("201", "international interchange, use the chip where possible; normal authorisation; no restrictions")]
	[InlineData("226", "international interchange, use the chip where possible; authorise online with the issuer; no restrictions, PIN if a PIN pad is present")]
	[InlineData("101", "international interchange; normal authorisation; no restrictions")]
	[InlineData("520", "national interchange only; authorise online with the issuer; no restrictions, PIN required")]
	[InlineData("999", "test card; digit 2 '9' reserved; digit 3 '9' reserved")]
	public void Each_digit_of_the_service_code_is_explained(string svc, string expected) =>
		Assert.Equal(expected, EmvTlvParser.ServiceCodeText(svc));

	[Fact]
	public void Tag_5F30_and_track_2_show_the_meaning()
	{
		Assert.Equal("0226  -->  226: international interchange, use the chip where possible; authorise online with the issuer; no restrictions, PIN if a PIN pad is present", Describe("5F30", "0226"));
		Assert.Contains("Service Code: 226 (international interchange, use the chip where possible; authorise online", Describe("57", "4761340000000019D31012261965139000000F"));
		Assert.Contains("[Invalid Service Code]", Describe("5F30", "02A6"));
	}

	[Theory]
	[InlineData("TEST/CARD", "[Name format OK]")]
	[InlineData("TEST CARD", "[Invalid: slash (/) missing between surname and first name]")]
	[InlineData("TEST/CARD/MR", "[Invalid: multiple slashes (2); exactly one separates surname and first name]")]
	public void The_cardholder_name_must_have_exactly_one_slash(string name, string state)
	{
		string d = Describe("5F20", Ascii(name + "   "));
		Assert.EndsWith(state, d);
		Assert.Contains($"-->  {name} [", d);
		Assert.Equal(!state.Contains("OK"), new EmvTlvParser().IsFailureState(state));   // red when wrong
	}

	[Fact]
	public void The_ALU_viewer_shows_the_same_name_check_and_service_code()
	{
		using var screen = new AluScreen { KeyStore = KeyProfileStore.Load(Path.Combine(Path.GetTempPath(), "svc_" + Guid.NewGuid().ToString("N") + ".json")) };
		Assert.True(screen.Load(AluTests.Build(), "x.alu", quiet: true));
		string all = screen.ExportText();
		Assert.Contains("TEST/CARD [Name format OK]", all);
		Assert.Contains("Service Code: 201 (international interchange", all);
	}
}
