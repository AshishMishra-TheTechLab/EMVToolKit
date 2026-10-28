using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Phase 2 groundwork: Amex Expresspay, JCB, Discover D-PAS, Interac and eftpos are
// recognised by AID, and the PPSE kernel identifier (9F2A) is checked against
// the scheme's EMV Book B kernel (02 Mastercard, 03 Visa, 04 Amex, 05 JCB,
// 06 Discover, 07 UnionPay).
public class KernelSchemeTests
{
	private static TagCatalog Shipped() => TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json"));

	[Theory]
	[InlineData("A00000002501", "Amex", "04")]
	[InlineData("A0000001523010", "Discover", "06")]
	[InlineData("A0000003241010", "Discover", "06")]   // Discover Zip
	[InlineData("A0000000651010", "JCB", "05")]
	[InlineData("A0000002771010", "Interac", "")]
	[InlineData("A00000038410", "eftpos", "")]
	[InlineData("A0000000041010", "MasterCard", "02")]
	[InlineData("A0000000031010", "Visa", "03")]
	[InlineData("A000000333010101", "UnionPay", "07")]
	public void The_scheme_and_its_kernel_are_known_from_the_AID(string aid, string scheme, string kernel)
	{
		var s = Shipped().FindByAid(aid);
		Assert.NotNull(s);
		Assert.Equal(scheme, s!.Name);
		Assert.Equal(kernel, s.Kernel);
	}

	private static PvtCheck Sch060(string kernel)
	{
		var pp = new ContactlessAndOdaTests.PayPassCard { PpseKernel = kernel };
		var r = EmvCardReader.Read(pp, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88" });
		return r.Checks.Single(c => c.Id == "SCH 060");
	}

	[Fact]
	public void The_PPSE_kernel_identifier_must_be_the_schemes_kernel()
	{
		Assert.Equal(PvtStatus.Pass, Sch060("02").Status);                     // Mastercard card, kernel 2
		var wrong = Sch060("03");
		Assert.Equal(PvtStatus.Fail, wrong.Status);
		Assert.Contains(wrong.Lines, l => l.Contains("names kernel 3") && l.Contains("kernel 2"));
		Assert.Equal(PvtStatus.Pass, Sch060("").Status);                       // absent: allowed, kernel from the AID
	}

	[Theory]
	[InlineData("82")]   // b8-b7 = 10: domestic kernel, short ID 2
	[InlineData("C2")]   // b8-b7 = 11: domestic kernel, short ID 2
	public void A_domestic_kernel_identifier_is_an_observation_not_a_kernel_match(string kernel)
	{
		var c = Sch060(kernel);
		Assert.Equal(PvtStatus.Warn, c.Status);                                // same short ID as Mastercard's, but not comparable
		Assert.Contains(c.Lines, l => l.Contains("domestic kernel"));
	}

	[Fact]
	public void Discover_and_its_second_AID_are_kernel_6()
	{
		var s = Shipped().FindByAid("A0000001524010");
		Assert.Equal("Discover", s!.Name);
		Assert.Equal("06", s.Kernel);
	}
}
