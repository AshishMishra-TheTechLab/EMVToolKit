using System.Text;
using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// A scripted card that computes real cryptograms from a synthetic IMK, so the
// live transaction path (GENERATE AC, ARPC, GENERATE AC, script) is verified
// end to end without hardware. Test BIN 476134, Luhn-valid PAN.
public class LiveTransactionTests
{
	private const string Pan = "4761340000000019", Psn = "01";
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private const string ImkSmi = "1111111122222222333333334444444C";
	private const string VisaAid = "A0000000031010", McAid = "A0000000041010";

	private static string T(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;
	private static string NameHex(string s) => HexUtil.Hex(Encoding.ASCII.GetBytes(s));
	private static string SelectApdu(string nameHex) => "00A40400" + (nameHex.Length / 2).ToString("X2") + nameHex + "00";

	// The card: one or two AIDs in the PPSE; Visa CVN 10 or 18 with the 4-byte
	// CVR tail (or full IAD), EXTERNAL AUTHENTICATE or 91-in-CDOL2 issuer
	// authentication.
	private sealed class CryptoCard : ICardTransport
	{
		public string Name => "Scripted"; public string Atr => "3B00";
		public EmvCrypto.AcMethod Method = EmvCrypto.AcMethod.VisaCvn18;
		public bool FullIadTail = true;          // CVN 18 convention; false = 4-byte CVR (CVN 10)
		public bool ExtAuth = true;              // AIP bit set → EXTERNAL AUTHENTICATE, else tag 91 in CDOL2
		public bool TwoAids;
		public readonly List<string> Received = new();
		public int Atc = 6;
		public string LastArqc = "";
		public bool IssuerAuthOk, ScriptOk;
		private readonly string _udk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		private readonly string _udkSmi = EmvCrypto.DeriveMasterKey(Pan, Psn, ImkSmi);
		private string _un = "";

		private string Aip => ExtAuth ? "1C00" : "1800";   // CVM + terminal risk management (+ EXTERNAL AUTHENTICATE); no ODA bits, the card carries no certificates
		private string Cdol1 => "9F02069F03069F1A0295055F2A029A039C019F3704";
		private string Cdol2 => ExtAuth ? "8A029F3704" : "910A8A029F3704";
		private string Iad(string cvr) => "06" + "01" + (Method == EmvCrypto.AcMethod.VisaCvn10 ? "0A" : "12") + cvr;

		public byte[] Transmit(byte[] apdu)
		{
			string a = HexUtil.Hex(apdu);
			Received.Add(a);
			return HexUtil.Bytes(Answer(a));
		}

		private string Answer(string a)
		{
			if (a == SelectApdu(NameHex(EmvCardReader.PpseName)))
			{
				string entries = T("61", T("4F", VisaAid) + T("50", NameHex("VISA DEBIT")));
				if (TwoAids) entries += T("61", T("4F", McAid) + T("50", NameHex("MASTERCARD")));
				return T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", entries))) + "9000";
			}
			if (a == SelectApdu(VisaAid) || a == SelectApdu(McAid))
				return T("6F", T("84", a.Substring(10, 14)) + T("A5", T("50", NameHex("VISA DEBIT")) + T("9F38", "9F3704"))) + "9000";
			if (a.StartsWith("80A80000"))
			{
				_un = a.Substring(14, 8);   // 80A80000 Lc 83 04 <UN>
				return T("77", T("82", Aip) + T("94", "08010100")) + "9000";
			}
			if (a == "00B2010C00")
				return T("70", T("5A", Pan) + T("5F24", "301231") + T("5F34", Psn) + T("5F20", "544553542F43415244") + T("8C", Cdol1) + T("8D", Cdol2) + T("9F4A", "82")) + "9000";   // 5F20 TEST/CARD: mandatory over contact
			if (a.StartsWith("80AE"))
			{
				int p1 = Convert.ToInt32(a.Substring(4, 2), 16);
				string data = a.Substring(10, a.Length - 12);
				bool second = LastArqc.Length > 0;
				if (!second) Atc++;
				string atc = Atc.ToString("X4");
				string cid = second ? (IssuerAuthOk ? "40" : "00") : (p1 == 0x80 ? "80" : "40");
				if (!second && !ExtAuth) { /* issuer auth arrives in tag 91 with CDOL2 */ }
				if (second && !ExtAuth) IssuerAuthOk = CheckArpc(data.Substring(0, 20)) && (cid = "40") == "40";
				if (second && !ExtAuth && !IssuerAuthOk) cid = "00";
				string cvr = "03" + (second ? "A0" : "80") + "0000";
				string iad = Iad(cvr);
				string input = data + Aip + atc + (FullIadTail ? iad : cvr);
				string ac = EmvCrypto.Arqc(Method, _udk, atc, _un, input);
				if (!second) LastArqc = ac;
				string body = cid + atc + ac + iad;
				return "80" + HexUtil.BerLength(body.Length / 2) + body + "9000";
			}
			if (a.StartsWith("0082"))
			{
				IssuerAuthOk = CheckArpc(a.Substring(10));
				return IssuerAuthOk ? "9000" : "6300";
			}
			if (a.StartsWith("8424") || a.StartsWith("8418"))
			{
				string header = a.Substring(0, 10), mac = a.Substring(10);
				string expect = EmvCrypto.Mac(EmvCrypto.SessionKeyForScript(_udkSmi, LastArqc), header + Atc.ToString("X4") + LastArqc, true, 8);
				ScriptOk = expect == mac;
				return ScriptOk ? "9000" : "6982";
			}
			return "6A82";
		}

		private bool CheckArpc(string data)
		{
			string sk = EmvCrypto.AcKey(Method, _udk, Atc.ToString("X4"), _un);
			if (data.Length == 20) return EmvCrypto.ArpcMethod1(sk, LastArqc, Encoding.ASCII.GetString(HexUtil.Bytes(data.Substring(16)))) == data.Substring(0, 16);
			if (data.Length == 16) return EmvCrypto.ArpcMethod2(sk, LastArqc, data.Substring(8)) == data.Substring(0, 8);
			return false;
		}
		public void Dispose() { }
	}

	private static LiveTransactionOptions Keys(ScriptChoice script = ScriptChoice.None, ArpcChoice arpc = ArpcChoice.Auto)
		=> new() { ImkAc = Imk, ImkSmi = ImkSmi, ImkSmc = Imk, Script = script, Arpc = arpc };

	// CryptoCard checks the script MAC in the EMV order only.
	internal static LiveTransactionResult RunScript(EmvCrypto.ScriptMacOrder order)
	{
		var keys = Keys(ScriptChoice.PinUnblock);
		keys.ScriptMacOrder = order;
		return LiveTransaction.Run(new CryptoCard(), new ReadOptions { Un = "0A0B0C0D" }, keys);
	}

	[Fact]
	public void CVN18_card_with_EXTERNAL_AUTHENTICATE_completes_ARQC_ARPC_TC()
	{
		var card = new CryptoCard();
		var t = LiveTransaction.Run(card, new ReadOptions { Un = "0A0B0C0D" }, Keys());

		Assert.True(t.ArqcVerified, string.Join("\n", t.Read.Trace));
		Assert.Equal("80", t.Cid1);
		Assert.Contains("Visa CVN 18", t.Method);
		Assert.Contains("+ IAD", t.Method);
		Assert.True(card.IssuerAuthOk, "the card accepted the ARPC");
		Assert.Contains(card.Received, a => a.StartsWith("0082000008"));   // method 2: ARPC(4) + CSU(4)
		Assert.Equal("40", t.Cid2);
		Assert.True(t.TcVerified);
		Assert.True(t.Completed);
		Assert.Equal(1, card.Received.Count(a => a.StartsWith("80AE8000")));
		Assert.Equal(1, card.Received.Count(a => a.StartsWith("80AE4000")));
	}

	[Fact]
	public void CVN10_card_with_issuer_data_in_CDOL2_is_detected_from_the_IAD_and_uses_ARPC_method_1()
	{
		var card = new CryptoCard { Method = EmvCrypto.AcMethod.VisaCvn10, FullIadTail = false, ExtAuth = false };
		var t = LiveTransaction.Run(card, new ReadOptions { Un = "0A0B0C0D" }, Keys());

		Assert.True(t.ArqcVerified, string.Join("\n", t.Read.Trace));
		Assert.Contains("Visa CVN 10", t.Method);
		Assert.Contains("CVR (4 bytes)", t.Method);
		Assert.DoesNotContain(card.Received, a => a.StartsWith("0082"));           // no EXTERNAL AUTHENTICATE
		Assert.Contains(t.Summary, s => s.Contains("tag 91 of CDOL2"));
		string gac2 = card.Received.Single(a => a.StartsWith("80AE4000"));
		Assert.Equal("80AE4000" + "10", gac2.Substring(0, 10));   // 91 (10 bytes) + 8A (2) + 9F37 (4) = 16 bytes of CDOL2 data
		Assert.Equal(44, gac2.Length);
		Assert.True(card.IssuerAuthOk);
		Assert.Equal("40", t.Cid2);
		Assert.True(t.TcVerified);
	}

	[Fact]
	public void Wrong_IMK_is_reported_and_the_transaction_stops_before_issuer_authentication()
	{
		var card = new CryptoCard();
		var keys = Keys(); keys.ImkAc = "A1B2C3D4E5F60718293A4B5C6D7E8F91";
		var t = LiveTransaction.Run(card, new ReadOptions { Un = "0A0B0C0D" }, keys);

		Assert.False(t.ArqcVerified);
		Assert.Contains(t.Summary, s => s.Contains("NOT verified"));
		Assert.DoesNotContain(card.Received, a => a.StartsWith("0082") || a.StartsWith("80AE4000"));
	}

	[Fact]
	public void Issuer_script_after_the_TC_is_accepted_with_the_IMK_SMI_and_rejected_with_a_wrong_one()
	{
		var card = new CryptoCard();
		var t = LiveTransaction.Run(card, new ReadOptions { Un = "0A0B0C0D" }, Keys(ScriptChoice.PinUnblock));
		Assert.True(t.ScriptSent && t.ScriptAccepted, string.Join("\n", t.Summary));
		Assert.Contains(card.Received, a => a.StartsWith("8424000008"));

		var wrong = Keys(ScriptChoice.ApplicationUnblock); wrong.ImkSmi = "A1B2C3D4E5F60718293A4B5C6D7E8F91";
		var t2 = LiveTransaction.Run(new CryptoCard(), new ReadOptions { Un = "0A0B0C0D" }, wrong);
		Assert.True(t2.ScriptSent);
		Assert.False(t2.ScriptAccepted);
	}

	[Fact]
	public void Card_reader_tab_lists_both_applications_and_reads_the_one_chosen()
	{
		Exception? failure = null;
		var t = new Thread(() =>
		{
			try
			{
				using var form = new CardReaderForm
				{
					ListOverride = () => new[] { "Scripted" },
					ConnectOverride = _ => new CryptoCard { TwoAids = true }
				};
				form.RefreshReaders();
				var first = form.ReadCard()!;
				Assert.Equal(new[] { VisaAid, McAid }, first.Aids);
				Assert.Equal(VisaAid, first.Aid);

				var combo = AllControls(form).OfType<ComboBox>().Single(c => c.Items.Contains(CardReaderForm.AutoAid));
				Assert.Equal(3, combo.Items.Count);
				Assert.Contains("MASTERCARD", combo.Items[2]!.ToString());

				form.SelectAid(McAid);
				form.SetIssuerKeys(Imk, ImkSmi, Imk);
				var second = form.ReadCard()!;
				Assert.Equal(McAid, second.Aid);
				Assert.Equal(McAid, form.SelectedAid);   // the choice survives the re-read

				var txn = form.RunTransaction();
				Assert.NotNull(txn);
				Assert.True(txn!.ArqcVerified && txn.TcVerified);
				var trace = AllControls(form).OfType<RichTextBox>().First(b => b.Text.Contains("TRANSACTION SUMMARY"));
				Assert.Contains("ARQC verified, second AC TC verified", trace.Text);
				// The mock answers the Mastercard AID with Visa data, so Mastercard's own
				// validation checks fail; only the card's approval is under test here.
				Assert.Contains("transaction approved", form.VerdictText, StringComparison.OrdinalIgnoreCase);
			}
			catch (Exception ex) { failure = ex; }
		});
		t.SetApartmentState(ApartmentState.STA);
		t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	private static IEnumerable<Control> AllControls(Control root)
	{
		foreach (Control c in root.Controls) { yield return c; foreach (var d in AllControls(c)) yield return d; }
	}
}

// Known answers taken from an MI Tool++ trace of an M/Chip test card: master
// key, ATC + UN session key, the cryptogram over the eight minimum elements,
// and the ARPC with the 2-byte response code.
public class MChipKnownAnswerTests
{
	private const string Imk = "6E46FE409DF704BCA75E7FF270B65E73";
	private const string Pan = "5441890500023783", Psn = "01";
	private const string Atc = "0120", Un = "5CCCE5E4";

	[Fact]
	public void Master_key_and_session_key_match_the_trace()
	{
		string mk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		Assert.Equal("D3E99B86FDA4089731ADB061134CBA67", mk);
		Assert.Equal("3F241289C5E5FAB6AEFBC90C555FEAFA", EmvCrypto.SessionKeyForAcWithUn(mk, Atc, Un));
	}

	[Fact]
	public void Cryptogram_over_the_minimum_set_matches_the_trace()
	{
		string mk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		string y = "000000000100" + "000000000000" + "0784" + "0040000000" + "0784" + "260928" + "00" + Un + "3900" + Atc + "A04001240000";
		Assert.Equal("482D61DA16E50850", EmvCrypto.Arqc(EmvCrypto.AcMethod.MChip, mk, Atc, Un, y));
	}

	[Fact]
	public void ARPC_with_the_binary_response_code_matches_the_trace()
	{
		string mk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		string sk = EmvCrypto.SessionKeyForAcWithUn(mk, Atc, Un);
		string withMk = EmvCrypto.ArpcMethod1Hex(mk, "482D61DA16E50850", "0010");
		string withSk = EmvCrypto.ArpcMethod1Hex(sk, "482D61DA16E50850", "0010");
		Assert.True(withMk == "5619291F89877677" || withSk == "5619291F89877677", $"MK → {withMk}, SK → {withSk}");
		Assert.Equal("5619291F89877677", LiveTransaction.MChipArpc(mk, sk, "482D61DA16E50850", "0010"));
	}
}

// An M/Chip card: long CDOL1, cryptogram over the eight minimum elements only,
// ATC + UN session key, 6-byte CVR, ARPC under the master key with a 2-byte
// response code, EXTERNAL AUTHENTICATE.
public class MChipTransactionTests
{
	private const string Pan = "5413330000000019", Psn = "01";   // MasterCard test BIN 541333, Luhn-valid
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private const string Aid = "A0000000041010";
	private static string T(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;
	private static string NameHex(string s) => HexUtil.Hex(Encoding.ASCII.GetBytes(s));
	private static string SelectApdu(string nameHex) => "00A40400" + (nameHex.Length / 2).ToString("X2") + nameHex + "00";

	private sealed class MChipCard : ICardTransport
	{
		public string Name => "Scripted"; public string Atr => "3B00";
		public readonly List<string> Received = new();
		public bool IssuerAuthOk;
		private readonly string _udk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk);
		private int _atc = 0x011F; private string _un = "", _lastArqc = "";
		private const string Cdol1 = "9F02069F03069F1A0295055F2A029A039C019F37049F35019F45029F4C089F34039F21039F7C14";
		private const string Cdol2 = "910A8A0295059F37049F4C08";
		private const string Aip = "1D00";   // byte 1 bit 3: issuer authentication via EXTERNAL AUTHENTICATE; CDA bit set but no ICC key, so not requested

		public byte[] Transmit(byte[] apdu) { string a = HexUtil.Hex(apdu); Received.Add(a); return HexUtil.Bytes(Answer(a)); }

		private string Answer(string a)
		{
			if (a == SelectApdu(NameHex(EmvCardReader.PpseName)))
				return T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", T("61", T("4F", Aid) + T("50", NameHex("MASTERCARD")))))) + "9000";
			if (a == SelectApdu(Aid)) return T("6F", T("84", Aid) + T("A5", T("50", NameHex("MASTERCARD")) + T("9F38", "9F3704"))) + "9000";
			if (a.StartsWith("80A80000")) { _un = a.Substring(14, 8); return T("77", T("82", Aip) + T("94", "08010100")) + "9000"; }
			if (a == "00B2010C00") return T("70", T("5A", Pan) + T("5F24", "301231") + T("5F34", Psn) + T("5F20", "544553542F43415244") + T("8C", Cdol1) + T("8D", Cdol2) + T("9F4A", "82")) + "9000";   // 5F20 TEST/CARD: mandatory over contact
			if (a.StartsWith("80AE"))
			{
				int p1 = Convert.ToInt32(a.Substring(4, 2), 16);
				string data = a.Substring(10, a.Length - 12);
				bool second = _lastArqc.Length > 0;
				if (!second) _atc++;
				string atc = _atc.ToString("X4");
				string cid = second ? (IssuerAuthOk ? "40" : "00") : (p1 == 0x80 ? "80" : "40");
				string cvr = second ? "A50001240000" : "A00001240000";
				string iad = "0110" + cvr + "0000000000000000";
				// Minimum set: first GENERATE AC takes them from CDOL1 (first 34 bytes);
				// the second keeps CDOL1's values but TVR and UN come from CDOL2.
				// 9F02(6) 9F03(6) 9F1A(2) = 28 hex, then TVR(5), then 5F2A(2) 9A(3) 9C(1) = 12 hex, then UN(4) → 58 hex in all.
				string min = second ? _first.Substring(0, 28) + data.Substring(24, 10) + _first.Substring(38, 12) + data.Substring(34, 8) : data.Substring(0, 58);
				string ac = EmvCrypto.Arqc(EmvCrypto.AcMethod.MChip, _udk, atc, _un, min + Aip + atc + cvr);
				if (!second) { _lastArqc = ac; _first = data; }
				string body = cid + atc + ac + iad;
				return "80" + HexUtil.BerLength(body.Length / 2) + body + "9000";
			}
			if (a.StartsWith("0082"))
			{
				string data = a.Substring(10);
				string expect = EmvCrypto.ArpcMethod1Hex(_udk, _lastArqc, data.Substring(16, 4));   // MK, 2-byte response code
				IssuerAuthOk = data.Length == 20 && data.Substring(0, 16) == expect && data.Substring(16, 4) == "0010";
				return IssuerAuthOk ? "9000" : "6300";
			}
			return "6A82";
		}
		private string _first = "";
		public void Dispose() { }
	}

	[Fact]
	public void MChip_card_verifies_over_the_minimum_set_and_accepts_the_master_key_ARPC()
	{
		var card = new MChipCard();
		var t = LiveTransaction.Run(card, new ReadOptions { Un = "5CCCE5E4" }, new LiveTransactionOptions { ImkAc = Imk });

		Assert.True(t.ArqcVerified, string.Join("\n", t.Read.Trace));
		Assert.Contains("M/Chip", t.Method);
		Assert.Contains("minimum set", t.Method);
		Assert.True(card.IssuerAuthOk, "the card accepted the ARPC under the master key with response code 0010");
		Assert.Contains(card.Received, a => a.StartsWith("008200000A"));   // ARPC(8) + response code(2)
		Assert.Equal("40", t.Cid2);
		Assert.True(t.TcVerified, string.Join("\n", t.Read.Trace));
		Assert.Contains(t.Read.Trace, l => l.StartsWith("ARPC (M/Chip): 3DES(MK-AC"));
	}
}

internal static class LiveTransactionTestsAccess
{
	public static LiveTransactionResult RunScript(EmvCrypto.ScriptMacOrder order) => LiveTransactionTests.RunScript(order);
}
