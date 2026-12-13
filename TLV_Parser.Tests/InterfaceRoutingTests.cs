using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// A dual-interface card in the reader's contact slot while "Contactless" is
// chosen: only the contact directory (PSE) answers. The read must not be
// validated as contactless (it would check the contact AIP 3900 against the
// Mastercard contactless rule and fail SCH 030). Synthetic data only.
public class InterfaceRoutingTests
{
	private sealed class ContactOnlyCard : ICardTransport
	{
		public string Name => "Generic Dual Reader 0";
		public string Atr => "3B6800000073C84000009000";      // a contact card's own ATR
		public byte[] Transmit(byte[] apdu)
		{
			string a = HexUtil.Hex(apdu);
			if (a.StartsWith("00A40400") && a.Contains(HexUtil.Hex(System.Text.Encoding.ASCII.GetBytes("2PAY.SYS.DDF01")))) return HexUtil.Bytes("6A82");
			if (a.StartsWith("00A40400")) return HexUtil.Bytes("6F1A840E315041592E5359532E4444463031A5088801025F2D02656E9000");
			return HexUtil.Bytes("6A82");
		}
		public void Dispose() { }
	}

	[Fact]
	public void A_contactless_read_answered_only_through_the_contact_slot_is_refused()
	{
		var ex = Assert.Throws<CardReadException>(() => EmvCardReader.Read(new ContactOnlyCard(), new ReadOptions { Interface = ReadInterface.Contactless }));
		Assert.Contains("contactless was not tested", ex.Message);
		Assert.Contains("contact interface", ex.Message);
	}

	[Fact]
	public void The_AIP_the_card_returned_wins_over_the_personalisation_image()
	{
		// Image with both GPO DGIs: A005 contact (3900), B005 contactless (1980).
		var parser = new EmvTlvParser();
		string perso = "XEMVA005" + "0E" + "3900" + "100102011801020020010200" + "~B005" + "0E" + "1980" + "300102013801020040010200";
		var img = CardImage.Build(parser.ParseEmvData(perso), parser.Scheme);
		Assert.Equal("3900", img.Aip);
		Assert.Equal("1980", img.ContactlessAip);

		Assert.Equal("1980", new CardReadResult { Interface = "contactless", Aip = "1980" }.AipFor(img));
		Assert.Equal("1980", new CardReadResult { Interface = "contactless" }.AipFor(img));   // no GPO answer: the contactless DGI
		Assert.Equal("3900", new CardReadResult { Interface = "contact" }.AipFor(img));
	}
}
