using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Round-trips: generate a CA record exactly as Save Record writes it, then
// parse it back. Keys are generated on the fly (1024-bit, e = 3); assertions
// are about structure and verification, so they hold for any generated key.
public class CaRecordParserTests
{
	[Theory]
	[InlineData("Visa",     "A000000003")]
	[InlineData("UnionPay", "A000000333")]
	[InlineData("Maal",     "A000000941")]
	[InlineData("Jaywan",   "A000000912")]
	public void Visa_format_record_round_trips_and_verifies(string scheme, string rid)
	{
		byte[] record = CaCreatorForm.GenerateRecord(scheme, rid, "04", "1230", 1024, "0101");

		var p = CaRecordParser.Parse(record);

		Assert.Equal("Visa", p.Format);
		Assert.Equal(rid, p.Rid);
		Assert.Equal("04", p.CaIndex);
		Assert.Equal("01010000", p.ServiceId);
		Assert.Equal("1230", p.Expiry);
		Assert.Equal(1024, p.KeyLengthBits);
		Assert.Equal("03", p.ExponentHex);
		Assert.True(p.Verified, string.Join(" | ", p.Problems));
	}

	[Theory]
	[InlineData("MasterCard", "A000000004")]
	[InlineData("Himyan",     "A000000884")]
	public void MasterCard_format_record_round_trips_and_verifies(string scheme, string rid)
	{
		byte[] record = CaCreatorForm.GenerateRecord(scheme, rid, "F1", "0931", 1024, null);

		var p = CaRecordParser.Parse(record);

		Assert.Equal("MasterCard", p.Format);
		Assert.Equal(rid, p.Rid);
		Assert.Equal("F1", p.CaIndex);
		Assert.Equal("0931", p.Expiry);
		Assert.Equal(6, p.CertSerial.Length);
		Assert.Equal(1024, p.KeyLengthBits);
		Assert.True(p.Verified, string.Join(" | ", p.Problems));
	}

	[Fact]
	public void Tampered_modulus_is_parsed_but_not_verified()
	{
		byte[] record = CaCreatorForm.GenerateRecord("Visa", "A000000003", "04", "1230", 1024, "0101");
		record[40] ^= 0x01;   // inside the modulus

		var p = CaRecordParser.Parse(record);

		Assert.Equal("04", p.CaIndex);
		Assert.False(p.Verified);
		Assert.NotEmpty(p.Problems);
	}

	[Fact]
	public void Tampered_file_hash_is_reported()
	{
		byte[] record = CaCreatorForm.GenerateRecord("Visa", "A000000003", "04", "1230", 1024, "0101");
		int hashOffset = 1 + 4 + 2 + 1 + 1 + 5 + 1 + 128 + 1;
		record[hashOffset] ^= 0xFF;

		var p = CaRecordParser.Parse(record);

		Assert.False(p.FileHashValid);
		Assert.True(p.StructureValid);   // the signature itself is untouched
		Assert.False(p.Verified);
	}

	[Fact]
	public void Unrelated_file_is_rejected_with_a_clear_message()
	{
		var junk = new byte[200];
		var ex = Assert.Throws<InvalidDataException>(() => CaRecordParser.Parse(junk));
		Assert.Contains("Unrecognised CA record", ex.Message);
	}

	[Fact]
	public void Truncated_record_is_rejected()
	{
		byte[] record = CaCreatorForm.GenerateRecord("Visa", "A000000003", "04", "1230", 1024, "0101");
		Assert.Throws<InvalidDataException>(() => CaRecordParser.Parse(record[..^5]));
	}
}
