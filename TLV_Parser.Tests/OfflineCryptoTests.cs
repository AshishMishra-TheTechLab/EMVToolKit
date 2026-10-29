using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The offline cryptography tests: SDA, DDA, CDA, CDA on the 2nd GEN AC and
// IDN, each run on its own with its own verdict. Synthetic keys, test BIN.
public class OfflineCryptoTests
{
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private static ReadOptions Opts(RsaPublicKey ca) => new() { Interface = ReadInterface.Contact, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? ca : null };
	private static OfflineTestResult Only(CardReadResult r, string id) => Assert.Single(r.OfflineTests, t => t.Id == id);

	[Fact]
	public void SDA_DDA_and_CDA_pass_on_a_card_that_supports_them()
	{
		var card = new ContactlessAndOdaTests.OdaCard("7900", withSda: true) { VaryIdn = true };   // SDA + DDA + CVM + TRM + CDA
		var r = OfflineTests.Run(card, Opts(card.CaKey), new LiveTransactionOptions(), TagCatalog.Current, new[] { "SDA", "DDA", "CDA", "IDN" }, null);
		Assert.Equal(StageStatus.Pass, Only(r, "SDA").Status);
		Assert.Equal(StageStatus.Pass, Only(r, "DDA").Status);
		Assert.Equal(StageStatus.Pass, Only(r, "CDA").Status);
		Assert.Equal(StageStatus.Pass, Only(r, "IDN").Status);
		Assert.Equal(new[] { "SDA", "DDA", "CDA", "IDN" }, r.OfflineTests.Select(t => t.Id));
		Assert.Contains(r.Stages, s => s.Name == "SDA · Signed static application data" && s.Status == StageStatus.Pass);
		Assert.Contains(r.Stages, s => s.Name == "IDN · Test verdict" && s.Status == StageStatus.Pass);
		Assert.Contains(r.Trace, l => l.Contains("TEST CDA"));
	}

	[Fact]
	public void A_test_the_card_does_not_support_is_not_applicable_and_a_repeated_IDN_fails()
	{
		var card = new ContactlessAndOdaTests.OdaCard();   // AIP 3900: no SDA; fixed ICC dynamic number
		var r = OfflineTests.Run(card, Opts(card.CaKey), new LiveTransactionOptions(), TagCatalog.Current, new[] { "SDA", "IDN" }, null);
		var sda = Only(r, "SDA");
		Assert.Equal(StageStatus.NotRun, sda.Status);
		Assert.StartsWith("Not applicable", sda.Summary);
		var idn = Only(r, "IDN");
		Assert.Equal(StageStatus.Fail, idn.Status);
		Assert.Contains("repeated the same number", idn.Summary);
	}

	[Fact]
	public void Without_the_CA_key_the_signatures_are_reported_as_not_verified()
	{
		var card = new ContactlessAndOdaTests.OdaCard();
		var r = OfflineTests.Run(card, new ReadOptions { Interface = ReadInterface.Contact, Un = "264A4E88", CaLookup = (rid, idx) => null }, new LiveTransactionOptions(), TagCatalog.Current, new[] { "DDA" }, null);
		var dda = Only(r, "DDA");
		Assert.Equal(StageStatus.Warn, dda.Status);
		Assert.Contains("not in the CA dictionary", dda.Summary);
	}

	[Fact]
	public void CDA_on_the_second_GENERATE_AC_passes_with_the_IMK_and_is_not_run_without_it()
	{
		var (card, opt) = CdaAndLogTests.CardAndOptions();
		var r = OfflineTests.Run(card, opt, new LiveTransactionOptions { ImkAc = Imk, Arpc = ArpcChoice.Method2 }, TagCatalog.Current, new[] { "CDA2" }, null);
		var t = Only(r, "CDA2");
		Assert.True(t.Status == StageStatus.Pass, t.Summary);

		var (card2, opt2) = CdaAndLogTests.CardAndOptions();
		var r2 = OfflineTests.Run(card2, opt2, new LiveTransactionOptions(), TagCatalog.Current, new[] { "CDA2" }, null);
		Assert.Equal(StageStatus.NotRun, Only(r2, "CDA2").Status);
		Assert.Contains("needs the IMK-AC", Only(r2, "CDA2").Summary);
	}

	[Fact]
	public void The_report_lists_each_test_with_its_verdict_and_the_tab_banner_names_them()
	{
		var card = new ContactlessAndOdaTests.OdaCard("7900", withSda: true) { VaryIdn = true };
		var r = OfflineTests.Run(card, Opts(card.CaKey), new LiveTransactionOptions(), TagCatalog.Current, new[] { "SDA", "DDA" }, null);
		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(TransactionReport.Build(r, null, "x", new ReadOptions(), null)));
		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		string xml = reader.ReadToEnd();
		Assert.Contains(">Offline cryptography tests<", xml);
		Assert.Contains(">SDA (contact)<", xml);
		Assert.Contains(">DDA (contact)<", xml);
		using var form = new CardReaderForm();
		form.Show(r);
		Assert.StartsWith("OFFLINE TESTS PASSED — SDA (contact) passed, DDA (contact) passed", form.VerdictText);
	}

	[Fact]
	public void The_selection_box_lists_the_five_offline_tests()
	{
		using var dlg = new TransactionPlanForm("Scripted", new LiveTransactionOptions { ImkAc = Imk }, "Auto", "No script", new PlanFacts());
		Assert.Equal(new[] { "SDA", "DDA", "CDA", "CDA on 2nd GEN AC", "IDN" }, dlg.OfflineTestNames);
		dlg.Set(new TransactionPlan { OfflineTests = new() { "DDA", "IDN" } });
		Assert.True(dlg.Collect());
		Assert.Equal(new[] { "DDA", "IDN" }, dlg.Plan.OfflineTests);
	}
}
