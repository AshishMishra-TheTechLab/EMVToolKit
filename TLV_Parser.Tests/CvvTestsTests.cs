using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Chip and magstripe CVV / CVC tests. Visa test CVK and test PAN; known
// answers from the Visa CVV guide (EmvCryptoTests): expiry 3012 gives
// iCVV 312 (service code 999) and CVV1 933 (service code 201).
public class CvvTestsTests
{
	private const string Cvk = "B3D338CE5BB3DA89B3A27664E9EA9494";
	private const string Pan = "4761340000000019";

	// track 2: PAN D 3012 201 | PVKI 0 | PVV 0000 | CVV at offset 5 (0-based) | 000
	private static string Chip57(string cvv) => Pan + "D3012201" + "00000" + cvv + "000" + "F";
	private static MagstripeInput Stripe(string cvv2, string? cvv1 = null, int? off2 = 5, int? off1 = null) => new()
	{
		Track2 = $";{Pan}=3012201" + "00000" + cvv2 + "000?",
		Track1 = cvv1 == null ? "" : $"%B{Pan}^TEST/CARD^3012201" + "00000" + cvv1 + "000000?",
		Track2Offset = off2, Track1Offset = off1
	};

	[Fact]
	public void The_chip_passes_with_the_iCVV_at_the_offset_and_fails_with_the_stripe_CVV()
	{
		var ok = CvvTests.Chip(Chip57("312"), null, Cvk, 5, contactless: false);
		Assert.Equal(StageStatus.Pass, ok.Status);
		Assert.Contains("iCVV 312 at offset 5", ok.Summary);

		var stripe = CvvTests.Chip(Chip57("933"), null, Cvk, 5, contactless: false);
		Assert.Equal(StageStatus.Fail, stripe.Status);
		Assert.Contains("carries the stripe CVV 933", stripe.Summary);

		var wrong = CvvTests.Chip(Chip57("777"), null, Cvk, 5, contactless: false);
		Assert.Equal(StageStatus.Fail, wrong.Status);
		Assert.Equal(StageStatus.Warn, CvvTests.Chip(Chip57("777"), null, Cvk, 5, contactless: true).Status);   // may be a dynamic value
	}

	[Fact]
	public void Without_an_offset_the_iCVV_is_found_by_search_and_without_a_CVK_the_test_does_not_run()
	{
		var found = CvvTests.Chip(Chip57("312"), null, Cvk, null, contactless: false);
		Assert.Equal(StageStatus.Pass, found.Status);
		Assert.Contains("offset 5 (no offset given; found by search)", found.Summary);
		Assert.Equal(StageStatus.NotRun, CvvTests.Chip(Chip57("312"), null, "", 5, false).Status);
		Assert.Equal(StageStatus.NotRun, CvvTests.Chip(null, null, Cvk, 5, false).Status);
	}

	[Fact]
	public void The_stripe_passes_with_CVV1_on_both_tracks_and_fails_with_the_iCVV_or_another_PAN()
	{
		var ok = CvvTests.Magstripe(Stripe("933", "933", 5, 5), Cvk, Pan);
		Assert.True(ok.Status == StageStatus.Pass, ok.Summary);
		Assert.Contains("on track 1 and track 2", ok.Summary);

		var icvv = CvvTests.Magstripe(Stripe("312"), Cvk, Pan);
		Assert.Equal(StageStatus.Fail, icvv.Status);
		Assert.Contains("carries the chip iCVV 312", icvv.Summary);

		var other = CvvTests.Magstripe(Stripe("933"), Cvk, "4761340000000027");
		Assert.Equal(StageStatus.Fail, other.Status);
		Assert.Contains("is not the chip PAN", other.Summary);

		var t1 = CvvTests.Magstripe(Stripe("933", "111", 5, 5), Cvk, Pan);
		Assert.Equal(StageStatus.Fail, t1.Status);
		Assert.Contains("track 1 value at offset 5 is not the CVV 933", t1.Summary);

		Assert.Equal(StageStatus.NotRun, CvvTests.Magstripe(null, Cvk, Pan).Status);
	}

	[Fact]
	public void Stripe_offset_never_falls_back_to_the_chip_iCVV_offset()
	{
		var stripe = Stripe("933", off2: null);
		var found = CvvTests.Magstripe(stripe, Cvk, Pan);
		Assert.Equal(StageStatus.Pass, found.Status);
		Assert.Contains(found.Lines, line => line.Contains("offset 5 (no offset given; found by search)"));
	}

	[Fact]
	public void Run_on_a_card_reads_track_2_and_gives_each_test_its_verdict_in_the_report()
	{
		var card = new ContactlessAndOdaTests.OdaCard(track57: Chip57("312"));
		var opt = new ReadOptions { Interface = ReadInterface.Contact, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null };
		var keys = new LiveTransactionOptions { Cvk = Cvk, ChipCvvOffset = 5, Magstripe = Stripe("933") };
		var r = OfflineTests.Run(card, opt, keys, TagCatalog.Current, new[] { "CVV-CHIP", "CVV-MAG" }, null);
		Assert.Equal(new[] { "CVV-CHIP", "CVV-MAG" }, r.OfflineTests.Select(t => t.Id));
		Assert.All(r.OfflineTests, t => Assert.True(t.Status == StageStatus.Pass, t.Summary));
		Assert.Contains(r.Stages, s => s.Name == "Chip CVV / iCVC · Chip CVV / iCVC" && s.Evidence.Any(e => e.Contains("iCVV / iCVC computed") && e.Contains("312")));
		Assert.Empty(r.Checks);

		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(TransactionReport.Build(r, null, "x", new ReadOptions(), null)));
		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		string xml = reader.ReadToEnd();
		Assert.Contains(">Chip CVV / iCVC (contact)<", xml);
		Assert.Contains(">Magstripe CVV / CVC1 (contact)<", xml);
	}

	[Fact]
	public void The_selection_box_offers_both_tests_asks_for_the_CVK_and_passes_it_on()
	{
		using var dlg = new TransactionPlanForm("Scripted", new LiveTransactionOptions { ImkAc = "0123456789ABCDEFFEDCBA9876543210", Cvk = Cvk, ChipCvvOffset = 5 }, "Auto", "No script", new PlanFacts());
		Assert.Equal(new[] { "Chip CVV / iCVC", "Magstripe CVV / CVC1", "CVV2 / CVC2", "Chip PVV", "Magstripe PVV" }, dlg.CvvTestNames);
		dlg.Set(new TransactionPlan { OfflineTests = new() { "CVV-CHIP", "CVV-MAG" }, Track2 = Stripe("933").Track2, Track2Offset = 5 });
		Assert.True(dlg.Collect(), dlg.Problem);
		Assert.Equal(Cvk, dlg.Plan.Cvk);
		Assert.Equal(5, dlg.Plan.ChipCvvOffset);
		var keys = new LiveTransactionOptions();
		dlg.Plan.ApplyTo(keys);
		Assert.Equal(Cvk, keys.Cvk);
		Assert.NotNull(keys.Magstripe);

		using var noKey = new TransactionPlanForm("Scripted", new LiveTransactionOptions(), "Auto", "No script", new PlanFacts());
		noKey.Set(new TransactionPlan { OfflineTests = new() { "CVV-CHIP" } });
		Assert.False(noKey.Validate());
		Assert.Contains("CVK", noKey.Problem);
	}
}
