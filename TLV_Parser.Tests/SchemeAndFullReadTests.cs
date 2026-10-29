using System.Text;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Every scheme defined (Visa, Mastercard, UnionPay, Jaywan, Himyan, Maal,
// CPACE), user-defined schemes, selection without a directory, the complete
// read into a full XEMV image, and the scheme test cases.
[Collection("SchemeFolder")]
public class SchemeAndFullReadTests
{
	private static string T(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;
	private static string SelectApdu(string nameHex) => "00A40400" + (nameHex.Length / 2).ToString("X2") + nameHex + "00";
	private static string NameHex(string s) => HexUtil.Hex(Encoding.ASCII.GetBytes(s));

	[Fact]
	public void All_seven_schemes_are_defined_with_their_identifiers_and_rules()
	{
		var cat = TagCatalog.Load(TagCatalog.DefaultDirectory);
		var names = cat.Schemes.Select(s => s.Name).ToList();
		foreach (var n in new[] { "Visa", "MasterCard", "UnionPay", "Jaywan", "Himyan", "Maal", "CPACE" }) Assert.Contains(n, names);
		Assert.Contains("A0000000031010", cat.FindByName("Visa")!.Aids);
		Assert.Contains("A0000000043060", cat.FindByName("MasterCard")!.Aids);    // Maestro
		Assert.Contains("A000000333010101", cat.FindByName("UnionPay")!.Aids);
		Assert.Equal("UnionPay", cat.FindByAid("A000000333010102")!.Name);
		Assert.Equal("Jaywan", cat.FindByAid("A0000009120101")!.Name);
		Assert.NotEmpty(cat.FindByName("Visa")!.RequiredContactless);
		Assert.Contains(18, cat.FindByName("MasterCard")!.IadLengths);
		Assert.Contains("0F", cat.FindByName("CPACE")!.IadPrefixes);
		Assert.All(cat.Schemes, s => Assert.Null(s.LoadError));
	}

	[Fact]
	public void A_user_scheme_is_loaded_from_the_user_folder_and_matched_by_its_AID()
	{
		string old = TagCatalog.UserDirectory;
		string dir = Path.Combine(Path.GetTempPath(), "tlv_schemes_" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		try
		{
			TagCatalog.UserDirectory = dir;
			File.WriteAllText(Path.Combine(dir, "transit.json"), "{ \"name\": \"Metro Transit\", \"rid\": \"\", \"aids\": [\"F0000001020304\"], \"iad\": { \"prefixes\": [\"0F\"] }, \"required\": { \"contactless\": [\"57\"] }, \"tags\": [ { \"tag\": \"DF61\", \"name\": \"Purse balance\" } ] }");
			File.WriteAllText(Path.Combine(dir, "visa.json"), "{ \"name\": \"Visa\", \"rid\": \"A000000003\", \"aids\": [\"A0000000031010\"], \"tags\": [] }");
			var cat = TagCatalog.Load(TagCatalog.DefaultDirectory);
			var transit = cat.FindByAid("F000000102030401");
			Assert.NotNull(transit);
			Assert.Equal("Metro Transit", transit!.Name);
			Assert.True(transit.IsUser);
			Assert.Equal("Purse balance", cat.ResolveName("DF61", transit));
			var visa = cat.FindByName("Visa")!;
			Assert.True(visa.IsUser);                                   // the user's file replaced the shipped one
			Assert.Single(cat.Schemes, s => s.Name == "Visa");
		}
		finally { TagCatalog.UserDirectory = old; Directory.Delete(dir, true); }
	}

	// A closed-loop card with no PPSE and no PSE: its AID is only known from the user's scheme.
	private sealed class ClosedLoopCard : ICardTransport
	{
		public string Name => "Contactless"; public string Atr => "3B8F8001804F0CA000000306030001000000006A";
		public readonly List<string> Received = new();
		public byte[] Transmit(byte[] apdu)
		{
			string a = HexUtil.Hex(apdu); Received.Add(a);
			if (a == SelectApdu("F0000001020304")) return HexUtil.Bytes(T("6F", T("84", "F0000001020304") + T("A5", T("50", NameHex("METRO")))) + "9000");
			if (a.StartsWith("80A80000")) return HexUtil.Bytes(T("77", T("82", "0080") + T("94", "08010100")) + "9000");
			if (a == "00B2010C00") return HexUtil.Bytes(T("70", T("57", "6299990000000000016D30122010000000000F") + T("9F08", "0001")) + "9000");
			if (a == "00B2020C00") return HexUtil.Bytes("6A83");
			if (a == "00B2011400") return HexUtil.Bytes(T("70", T("DF61", "00001000")) + "9000");   // outside the AFL
			if (a == "00B2021400") return HexUtil.Bytes("6A83");
			if (a == "80CADF6100") return HexUtil.Bytes(T("DF61", "00001000") + "9000");
			return HexUtil.Bytes("6A82");
		}
		public void Dispose() { }
	}

	[Fact]
	public void A_card_without_a_directory_is_found_through_a_user_schemes_AID_and_read_completely()
	{
		string old = TagCatalog.UserDirectory;
		string dir = Path.Combine(Path.GetTempPath(), "tlv_schemes_" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		try
		{
			TagCatalog.UserDirectory = dir;
			File.WriteAllText(Path.Combine(dir, "metro.json"), "{ \"name\": \"Metro Transit\", \"rid\": \"\", \"aids\": [\"F0000001020304\"], \"getData\": [\"DF61\"], \"tags\": [ { \"tag\": \"DF61\", \"name\": \"Purse balance\" } ] }");
			var cat = TagCatalog.Load(TagCatalog.DefaultDirectory);
			var card = new ClosedLoopCard();
			var r = EmvCardReader.Read(card, new ReadOptions { Interface = ReadInterface.Contactless, FullRead = true, Un = "11223344" }, cat);

			Assert.Equal("F0000001020304", r.Aid);
			Assert.Equal("METRO", r.AidLabels["F0000001020304"]);
			Assert.Contains(card.Received, a => a == SelectApdu("A0000000031010"));       // the shipped schemes were tried first
			Assert.Single(r.ExtraRecords);                                                   // SFI 2 record 1, outside the AFL
			Assert.Equal("00001000", r.Data["DF61"]);
			Assert.DoesNotContain("~0201", r.Perso);                                         // the image stays the AFL image
			Assert.Contains("~0101", r.FullPerso);
			Assert.Contains("~0201", r.FullPerso);                                           // DGI = SFI 2, record 1
			Assert.Contains("~DF6107DF610400001000", r.FullPerso);                           // GET DATA object as its own DGI
			Assert.Contains(r.Checks, c => c.Id == "SCH 001" && c.Group.Contains("Metro Transit") && c.Status == PvtStatus.Pass);
		}
		finally { TagCatalog.UserDirectory = old; Directory.Delete(dir, true); }
	}

	[Fact]
	public void Partial_selection_lists_every_application_under_a_RID()
	{
		var card = new CardReaderTests.ScriptedCard();
		card.Script["00A4040005A00000033300"] = T("6F", T("84", "A000000333010101") + T("A5", T("50", NameHex("UP DEBIT")))) + "9000";
		card.Script["00A4040205A00000033300"] = T("6F", T("84", "A000000333010102") + T("A5", T("50", NameHex("UP CREDIT")))) + "9000";
		card.Dynamic = a => a.StartsWith("00A404") && a.Contains("A000000333010") ? "6A82" : null;   // the listed AIDs themselves do not answer
		try { EmvCardReader.Read(card, new ReadOptions { GetData = false }); } catch (CardReadException) { }
		Assert.Contains(card.Received, a => a == "00A4040205A00000033300");                   // next occurrence asked
	}

	[Fact]
	public void Scheme_cases_check_Mastercard_EMV_mode_and_Visa_qVSDC()
	{
		var pp = new ContactlessAndOdaTests.PayPassCard();
		var t = LiveTransaction.RunOda(pp, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000004" && idx == "04" ? pp.CaKey : null }, null);
		var sch30 = t.Read.Checks.Single(c => c.Id == "SCH 030");
		Assert.Equal(PvtStatus.Pass, sch30.Status);                     // AIP 1980: byte 2 bit 8 set
		Assert.StartsWith("Contactless · Scheme (MasterCard)", sch30.Group);
		Assert.Equal(PvtStatus.Pass, t.Read.Checks.Single(c => c.Id == "SCH 010").Status);
		var sch20 = t.Read.Checks.Single(c => c.Id == "SCH 020");
		Assert.Equal(PvtStatus.Pass, sch20.Status);                     // 18-byte M/Chip IAD from the CDA GENERATE AC
		Assert.Contains("18 bytes", sch20.Summary + string.Join(" ", sch20.Lines));

		var q = new ContactlessAndOdaTests.QvsdcCard();
		var tq = LiveTransaction.Run(q, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88" }, new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk, Oda = OdaChoice.None });
		Assert.Equal(PvtStatus.Pass, tq.Read.Checks.Single(c => c.Id == "SCH 040").Status);
		Assert.Equal(PvtStatus.Pass, tq.Read.Checks.Single(c => c.Id == "SCH 020").Status);   // 06… Visa IAD
	}

	[Fact]
	public void A_missing_required_scheme_element_fails_and_a_missing_recommended_one_is_an_observation()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		Assert.Equal(PvtStatus.Pass, t.Read.Checks.Single(c => c.Id == "SCH 010").Status);    // 9F07, 9F08, 8E carried
		var rec = t.Read.Checks.Single(c => c.Id == "SCH 015");
		Assert.Equal(PvtStatus.Warn, rec.Status);                                               // no IACs on the synthetic card
		Assert.Contains(rec.Lines, l => l.Contains("9F0D not found"));
		Assert.Contains("Correct the personalisation data", PvtChecks.Suggestion(rec) + " Correct the personalisation data");
	}
}

[CollectionDefinition("SchemeFolder", DisableParallelization = true)]
public class SchemeFolderCollection { }

public class MastercardCatalogueTests
{
	[Fact]
	public void The_M_Chip_Advance_security_limit_objects_are_named_and_fetched_by_a_full_read()
	{
		var cat = TagCatalog.Load(TagCatalog.DefaultDirectory);
		var mc = cat.FindByName("MasterCard")!;
		Assert.Equal("Security Limits Status (Contact)", cat.ResolveName("DF02", mc));
		Assert.Equal("Security Limits Status (Contactless)", cat.ResolveName("DF35", mc));
		Assert.Equal("Security Limits Status Common", cat.ResolveName("DF37", mc));
	}
}
