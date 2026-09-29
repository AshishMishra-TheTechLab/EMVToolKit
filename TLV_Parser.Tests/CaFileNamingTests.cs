using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

public class CaFileNamingTests
{
	[Theory]
	[InlineData("Visa",     "01010000", "04", "01010000.V04")]
	[InlineData("UnionPay", "01010000", "04", "01010000.C04")]
	[InlineData("UnionPay", "ABCD0000", "0F", "ABCD0000.C0F")]
	[InlineData("Maal",     "01010000", "04", "01010000.V04")]   // same convention as Visa
	[InlineData("Jaywan",   "01010000", "04", "01010000.V04")]
	public void Visa_format_schemes_name_the_record_file_by_service_id_letter_and_index(
		string scheme, string serviceId, string caIndex, string expected)
	{
		Assert.Equal(expected, CaCreatorForm.VisaStyleFileName(scheme, serviceId, caIndex));
	}

	[Theory]
	[InlineData("Visa", true)]
	[InlineData("UnionPay", true)]
	[InlineData("MasterCard", false)]
	[InlineData("Himyan", false)]
	[InlineData("Maal", true)]
	[InlineData("Jaywan", true)]
	public void Visa_UnionPay_Maal_and_Jaywan_use_the_Visa_CA_layout(string scheme, bool expected)
	{
		Assert.Equal(expected, CaCreatorForm.UsesVisaFormat(scheme));
	}
}
