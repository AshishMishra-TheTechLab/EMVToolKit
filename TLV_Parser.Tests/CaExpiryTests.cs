using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// CA key expiry: kept in the CA dictionary (MMYY, as the scheme publishes it)
// and checked against today and against the issuer certificate's expiry.
// Synthetic CA key and test card; the card's issuer certificate expires 12/30.
public class CaExpiryTests
{
	private static string Shipped => Path.Combine(AppContext.BaseDirectory, "ca-keys.json");
	private static string TempUser() => Path.Combine(Path.GetTempPath(), "tlv_tests_" + Guid.NewGuid().ToString("N"), "ca-keys.json");

	[Theory]
	[InlineData("12/30", "1230")]
	[InlineData("1230", "1230")]
	[InlineData("12/2030", "1230")]
	[InlineData("", "")]
	[InlineData("13/30", null)]
	public void The_expiry_is_normalised_to_MMYY(string typed, string? expected) =>
		Assert.Equal(expected, CaKeyEntry.NormaliseExpiry(typed));

	[Fact]
	public void The_expiry_is_saved_with_the_key_shown_as_MM_YY_and_carried_to_the_lookup()
	{
		var card = new ContactlessAndOdaTests.OdaCard();
		string user = TempUser();
		var store = CaKeyStore.Load(Shipped, user);
		store.Add("Visa", "A000000003", "E1", card.CaMod, "03", "test", "12/30");
		var again = CaKeyStore.Load(Shipped, user).Find("A000000003", "E1")!;
		Assert.Equal("1230", again.Expiry);
		Assert.Equal("12/30", again.ExpiryText);
		Assert.Equal("1230", again.Key.Expiry);
		Assert.Throws<ArgumentException>(() => store.Add("Visa", "A000000003", "E2", card.CaMod, "03", "", "99/99"));
		Assert.Equal("—", new CaKeyEntry().ExpiryText);
	}

	private static Dictionary<string, PvtCheck> Checks(string caExpiry)
	{
		var card = new ContactlessAndOdaTests.OdaCard();
		var ca = card.CaKey; ca.Expiry = caExpiry;
		var r = EmvCardReader.Read(card, new ReadOptions { Interface = ReadInterface.Contact, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? ca : null });
		return r.Checks.Where(c => c.Id.StartsWith("CA Key Expiry")).ToDictionary(c => c.Id);
	}

	[Fact]
	public void Without_a_CA_expiry_both_checks_are_not_applicable()
	{
		var c = Checks("");
		Assert.Equal(PvtStatus.NotApplicable, c["CA Key Expiry 001"].Status);
		Assert.Equal(PvtStatus.NotApplicable, c["CA Key Expiry 002"].Status);
	}

	[Fact]
	public void A_CA_key_outliving_the_issuer_certificate_passes_both()
	{
		var c = Checks("1231");
		Assert.True(c["CA Key Expiry 001"].Status == PvtStatus.Pass, string.Join(" | ", c["CA Key Expiry 001"].Lines));
		Assert.True(c["CA Key Expiry 002"].Status == PvtStatus.Pass, string.Join(" | ", c["CA Key Expiry 002"].Lines));
	}

	[Fact]
	public void An_issuer_certificate_outliving_the_CA_key_fails()
	{
		var c = Checks("1229");
		Assert.Equal(PvtStatus.Pass, c["CA Key Expiry 001"].Status);
		Assert.Equal(PvtStatus.Fail, c["CA Key Expiry 002"].Status);
		Assert.Contains(c["CA Key Expiry 002"].Lines, l => l.Contains("after the CA key (12/29)"));
	}

	[Fact]
	public void An_expired_CA_key_fails()
	{
		var c = Checks("0125");
		Assert.Equal(PvtStatus.Fail, c["CA Key Expiry 001"].Status);
		Assert.Contains(c["CA Key Expiry 001"].Lines, l => l.Contains("CA key expired on 2025-01-31"));
	}
}
