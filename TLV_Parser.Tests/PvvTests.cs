using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Visa PVV and CVV2 tests. Synthetic PVK and test PAN; the expected PVVs were
// computed separately with the .NET TripleDES primitive: TSP 3400000000111234
// → 25446B234362D5D7 → PVV 2544; TSP 3400000000121234 → D2EE55F67ACA44C0 → 2556.
public class PvvTests
{
	private const string Pvk = "0123456789ABCDEFFEDCBA9876543210";
	private const string Cvk = "B3D338CE5BB3DA89B3A27664E9EA9494";
	private const string Pan = "4761340000000019";

	[Theory]
	[InlineData('1', "2544")]
	[InlineData('2', "2556")]
	public void The_PVV_matches_the_independent_computation(char pvki, string expected) =>
		Assert.Equal(expected, EmvCrypto.Pvv(Pan, pvki, "1234", Pvk));

	[Fact]
	public void Only_the_four_leftmost_PIN_digits_count() =>
		Assert.Equal(EmvCrypto.Pvv(Pan, '1', "1234", Pvk), EmvCrypto.Pvv(Pan, '1', "123456", Pvk));

	[Fact]
	public void The_chip_PVV_passes_at_the_start_or_elsewhere_and_fails_with_a_wrong_PIN()
	{
		var ok = CvvTests.PvvChip(Pan + "D3012201" + "12544" + "312000F", Pvk, "1234");
		Assert.True(ok.Status == StageStatus.Pass, ok.Summary);
		Assert.Contains("PVKI 1 and PVV 2544 at offset 1", ok.Summary);
		Assert.DoesNotContain(ok.Lines, l => l.Contains("1234"));                        // the PIN is never written out

		var moved = CvvTests.PvvChip(Pan + "D3012201" + "000" + "22556" + "0F", Pvk, "1234");
		Assert.Contains("PVKI 2 and PVV 2556 at offset 4", moved.Summary);

		Assert.Equal(StageStatus.Fail, CvvTests.PvvChip(Pan + "D3012201" + "12544" + "312000F", Pvk, "9999").Status);
		Assert.Equal(StageStatus.NotRun, CvvTests.PvvChip(Pan + "D3012201" + "12544F", "", "1234").Status);
		Assert.Equal(StageStatus.NotRun, CvvTests.PvvChip(Pan + "D3012201" + "12544F", Pvk, "").Status);
	}

	[Fact]
	public void The_stripe_PVV_checks_track_2_and_track_1()
	{
		var both = CvvTests.PvvMagstripe(new MagstripeInput { Track2 = $";{Pan}=3012201" + "12544933000?", Track1 = $"%B{Pan}^TEST/CARD^3012201" + "12544933000000?" }, Pvk, "1234");
		Assert.True(both.Status == StageStatus.Pass, both.Summary);
		var t1 = CvvTests.PvvMagstripe(new MagstripeInput { Track2 = $";{Pan}=3012201" + "12544933000?", Track1 = $"%B{Pan}^TEST/CARD^3012201" + "00000933000000?" }, Pvk, "1234");
		Assert.Equal(StageStatus.Fail, t1.Status);
		Assert.Contains("track 1 does not", t1.Summary);
	}

	[Fact]
	public void CVV2_passes_with_the_printed_value_under_either_expiry_layout()
	{
		string mmyy = EmvCrypto.Cvv(Pan, "1230", "000", Cvk), yymm = EmvCrypto.Cvv(Pan, "3012", "000", Cvk);
		Assert.Contains("MMYY", CvvTests.Cvv2(Pan, "301231", mmyy, Cvk).Summary);
		Assert.Equal(StageStatus.Pass, CvvTests.Cvv2(Pan, "301231", yymm, Cvk).Status);
		string wrong = new[] { "000", "111", "222" }.First(x => x != mmyy && x != yymm);
		Assert.Equal(StageStatus.Fail, CvvTests.Cvv2(Pan, "301231", wrong, Cvk).Status);
		Assert.Equal(StageStatus.NotRun, CvvTests.Cvv2(Pan, "301231", "", Cvk).Status);
	}

	[Fact]
	public void The_selection_box_offers_the_new_tests_and_asks_for_PVK_PIN_and_CVV2()
	{
		using var dlg = new TransactionPlanForm("Scripted", new LiveTransactionOptions { ImkAc = Pvk, Cvk = Cvk, Pvk = Pvk }, "Auto", "No script", new PlanFacts());
		Assert.Equal(new[] { "Chip CVV / iCVC", "Magstripe CVV / CVC1", "CVV2 / CVC2", "Chip PVV", "Magstripe PVV" }, dlg.CvvTestNames);
		dlg.Set(new TransactionPlan { OfflineTests = new() { "PVV-CHIP" } });
		Assert.False(dlg.Validate());
		Assert.Contains("PIN", dlg.Problem);
		dlg.Set(new TransactionPlan { OfflineTests = new() { "PVV-CHIP", "CVV2" }, PvvPin = "1234", Cvv2 = "123" });
		Assert.True(dlg.Validate(), dlg.Problem);
		var keys = new LiveTransactionOptions();
		dlg.Plan.ApplyTo(keys);
		Assert.Equal((Pvk, "1234", "123"), (keys.Pvk, keys.PvvPin, keys.Cvv2));
	}

	[Fact]
	public void Run_on_a_card_gives_the_PVV_test_its_verdict()
	{
		var card = new ContactlessAndOdaTests.OdaCard(track57: Pan + "D3012201" + "12544" + "312000F");
		var opt = new ReadOptions { Interface = ReadInterface.Contact, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null };
		var r = OfflineTests.Run(card, opt, new LiveTransactionOptions { Pvk = Pvk, PvvPin = "1234" }, TagCatalog.Current, new[] { "PVV-CHIP" }, null);
		var t = Assert.Single(r.OfflineTests);
		Assert.True(t.Status == StageStatus.Pass, t.Summary);
		Assert.Contains(r.Stages, s => s.Name == "Chip PVV · Chip PVV" && s.Status == StageStatus.Pass);
		Assert.DoesNotContain(r.Trace, l => l.Contains("PIN 1234"));
	}

	[Fact]
	public void The_key_profile_keeps_the_PVK_protected()
	{
		string file = Path.Combine(Path.GetTempPath(), "pvk_" + Guid.NewGuid().ToString("N") + ".json");
		try
		{
			var store = KeyProfileStore.Load(file);
			store.Upsert(new KeyProfile { Name = "t", Bins = new() { "476134" }, Pvk = Pvk });
			store.Save();
			Assert.DoesNotContain(Pvk, File.ReadAllText(file));
			Assert.Equal(Pvk, KeyProfileStore.Load(file).Profiles.Single().Pvk);
		}
		finally { File.Delete(file); }
	}
}
