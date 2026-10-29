using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// PSE EXP 020: a PPSE entry that carries only the AID is not a difference
// (UL agrees); values present in both places must match and are shown as text.
public class DirectoryVsFciTests
{
	[Fact]
	public void A_label_only_in_the_application_FCI_is_not_a_failure_and_is_shown_as_text()
	{
		var pp = new ContactlessAndOdaTests.PayPassCard { PpseLabel = false };
		var r = EmvCardReader.Read(pp, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88" });
		var c = r.Checks.Single(x => x.Id == "PSE EXP 020");
		Assert.True(c.Status == PvtStatus.Pass, string.Join(" | ", c.Lines));
		Assert.Contains(c.Lines, l => l.Contains("only in the application FCI (\"Mastercard\" (4D617374657263617264))"));
	}

	[Fact]
	public void A_label_that_differs_between_directory_and_FCI_still_fails()
	{
		var pp = new ContactlessAndOdaTests.PayPassCard { PpseLabelText = "Other" };
		var r = EmvCardReader.Read(pp, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88" });
		var c = r.Checks.Single(x => x.Id == "PSE EXP 020");
		Assert.Equal(PvtStatus.Fail, c.Status);
		Assert.Contains(c.Lines, l => l.Contains("directory \"Other\"") && l.Contains("application FCI \"Mastercard\""));
	}

	[Fact]
	public void An_offline_test_run_carries_no_validation_checks()
	{
		var card = new ContactlessAndOdaTests.OdaCard();
		var r = OfflineTests.Run(card, new ReadOptions { Interface = ReadInterface.Contact, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null }, new LiveTransactionOptions(), TagCatalog.Current, new[] { "DDA" }, null);
		Assert.Empty(r.Checks);
		Assert.Single(r.OfflineTests);
	}
}
