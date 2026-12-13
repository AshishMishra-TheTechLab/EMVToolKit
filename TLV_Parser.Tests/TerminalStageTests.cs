using System.Numerics;
using System.Text;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The terminal-side stages a real terminal runs before and around GENERATE AC:
// processing restrictions, terminal risk management, terminal action analysis,
// cardholder verification (offline PIN), DDA, unable-to-go-online, script timing.
// Scripted card, synthetic keys, test BIN 476134.
public class TerminalStageTests
{
	private const string Pan = "4761340000000019", Psn = "01", Aid = "A0000000031010";
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210", ImkSmi = "1111111122222222333333334444444C";
	private static string T(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;
	private static string NameHex(string s) => HexUtil.Hex(Encoding.ASCII.GetBytes(s));
	private static string SelectApdu(string nameHex) => "00A40400" + (nameHex.Length / 2).ToString("X2") + nameHex + "00";
	private static (string, string) Key(int bits) { var (n, d) = IpkRequestBuilder.GenerateKey(bits, 3); return (Fixed(n, bits / 8), Fixed(d, bits / 8)); }
	private static string Fixed(BigInteger v, int bytes) { byte[] raw = v.ToByteArray(isUnsigned: true, isBigEndian: true); var p = new byte[bytes]; Buffer.BlockCopy(raw, 0, p, bytes - raw.Length, raw.Length); return Convert.ToHexString(p); }

	// A Visa CVN 18 card with a CVM list (plaintext PIN, else signature), IACs,
	// velocity limits, a DDA key chain, and a PIN of 1234 with 3 tries.
	internal sealed class Card : ICardTransport
	{
		public string Name => "Scripted"; public string Atr => "3B00";
		public readonly List<string> Received = new();
		public string Aip = "3C00";                 // SDA? no: DDA + CVM + TRM + issuer auth (EXTERNAL AUTHENTICATE)
		public string Iac0E = "0000000000", Iac0F = "0000000000", Iac0D = "0000000000";
		public string Auc = "FF00";                 // everything allowed
		public string LastOnlineAtc = "0005";       // ATC before = 0006 → 1 offline transaction
		public string Lcol = "05", Ucol = "0A";
		public int PinTries = 3;
		public string CvmRules = "4103" + "1E03" + "1F00";
		public bool DeclineFirst;
		public bool IssuerAuthOk;
		public readonly string CaMod, CaPriv, IpkMod, IpkPriv, IccMod, IccPriv, Cert90, Rem92, Cert9F46, Rem9F48;
		private int _atc = 6; private string _un = "", _lastArqc = "";
		private readonly string _udk = EmvCrypto.DeriveMasterKey(Pan, Psn, Imk), _udkSmi = EmvCrypto.DeriveMasterKey(Pan, Psn, ImkSmi);
		private const string Cdol1 = "9F02069F03069F1A0295055F2A029A039C019F37049F35019F3403", Cdol2 = "8A029F3704";
		public string Rec => T("5A", Pan) + T("5F24", "301231") + T("5F34", Psn) + T("8C", Cdol1) + T("8D", Cdol2) + T("9F4A", "82") + T("5F28", "0784")
			+ T("8E", "0000000000000000" + CvmRules)   // default X=0 Y=0: plaintext PIN if supported, else signature, else no CVM
			+ T("9F0E", Iac0E) + T("9F0F", Iac0F) + T("9F0D", Iac0D) + T("9F07", Auc) + T("9F14", Lcol) + T("9F23", Ucol) + T("9F49", "9F3704") + T("9F08", "0002");

		public Card()
		{
			(CaMod, CaPriv) = Key(1024); (IpkMod, IpkPriv) = Key(1024); (IccMod, IccPriv) = Key(896);
			Cert90 = EmvCertificates.BuildIssuerCert(CaMod, CaPriv, "47613400", "1230", "00001F", IpkMod, "03", out Rem92);
			Cert9F46 = EmvCertificates.BuildIccCert(IpkMod, IpkPriv, Pan, "1230", "00001F", IccMod, "03", Rec + Aip, out Rem9F48);
		}
		public RsaPublicKey CaKey => new() { ModulusHex = CaMod, ExponentHex = "03" };

		public byte[] Transmit(byte[] apdu) { string a = HexUtil.Hex(apdu); Received.Add(a); return HexUtil.Bytes(Answer(a)); }
		private string Answer(string a)
		{
			if (a == SelectApdu(NameHex(EmvCardReader.PpseName))) return T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", T("61", T("4F", Aid))))) + "9000";
			if (a == SelectApdu(Aid)) return T("6F", T("84", Aid) + T("A5", T("50", NameHex("VISA")) + T("9F38", "9F3704"))) + "9000";
			if (a.StartsWith("80A80000")) { _un = a.Substring(14, 8); return T("77", T("82", Aip) + T("94", "08010101" + "10010200")) + "9000"; }
			if (a == "00B2010C00") return T("70", Rec) + "9000";
			if (a == "00B2011400") return T("70", T("8F", "04") + T("90", Cert90) + T("92", Rem92) + T("9F32", "03")) + "9000";
			if (a == "00B2021400") return T("70", T("9F46", Cert9F46) + T("9F47", "03") + T("9F48", Rem9F48)) + "9000";
			if (a == "80CA9F3600") return T("9F36", _atc.ToString("X4")) + "9000";
			if (a == "80CA9F1300") return T("9F13", LastOnlineAtc) + "9000";
			if (a == "80CA9F1700") return T("9F17", PinTries.ToString("X2")) + "9000";
			if (a.StartsWith("0020008008"))
			{
				if (PinTries == 0) return "6983";
				if (a.Substring(10) == "241234FFFFFFFFFF") { PinTries = 3; return "9000"; }
				PinTries--; return PinTries == 0 ? "6983" : "63C" + PinTries.ToString("X1");
			}
			if (a.StartsWith("00880000"))
			{
				string ddol = a.Substring(10, a.Length - 12);
				return "80" + HexUtil.BerLength(IccMod.Length / 2) + EmvCertificates.BuildDda(IccMod, IccPriv, "0102030405060708", ddol) + "9000";
			}
			if (a.StartsWith("80AE"))
			{
				int p1 = Convert.ToInt32(a.Substring(4, 2), 16);
				string data = a.Substring(10, a.Length - 12);
				bool second = _lastArqc.Length > 0;
				if (!second) _atc++;
				string atc = _atc.ToString("X4");
				string req = (p1 & 0xC0) switch { 0x80 => "80", 0x40 => "40", _ => "00" };
				string cid = second ? (req == "40" && IssuerAuthOk ? "40" : "00") : req;   // the card follows the terminal; TC after issuer auth only
				if (!second && DeclineFirst) cid = "00";                                  // the card declines offline whatever was asked
				if (second && req == "40" && !IssuerAuthOk && Received.Count(x => x.StartsWith("0082")) == 0) cid = "40";   // unable to go online: card approves offline
				string cvr = "03" + (second ? "A0" : "80") + "0000";
				string iad = "06" + "01" + "12" + cvr;
				string ac = EmvCrypto.Arqc(EmvCrypto.AcMethod.VisaCvn18, _udk, atc, _un, data + Aip + atc + iad);
				if (!second) _lastArqc = ac;
				string body = cid + atc + ac + iad;
				return "80" + HexUtil.BerLength(body.Length / 2) + body + "9000";
			}
			if (a.StartsWith("0082"))
			{
				string sk = EmvCrypto.SessionKeyForAc(_udk, _atc.ToString("X4"));
				string data = a.Substring(10);
				IssuerAuthOk = EmvCrypto.ArpcMethod2(sk, _lastArqc, data.Substring(8, 8)) == data.Substring(0, 8);
				return IssuerAuthOk ? "9000" : "6300";
			}
			if (a.StartsWith("8424") || a.StartsWith("8418"))
			{
				string header = a.Substring(0, 10), mac = a.Substring(10);
				return EmvCrypto.Mac(EmvCrypto.SessionKeyForScript(_udkSmi, _lastArqc), header + _atc.ToString("X4") + _lastArqc, true, 8) == mac ? "9000" : "6982";
			}
			return "6A82";
		}
		public void Dispose() { }
	}

	private static ReadOptions Opts(Card c, string amount = "000000000100") => new()
	{
		Un = "264A4E88", Amount = amount, Country = "0784", Currency = "0784",
		CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? c.CaKey : null
	};
	private static LiveTransactionOptions Keys(string pin = "", FirstAcChoice first = FirstAcChoice.TerminalDecision, ScriptChoice script = ScriptChoice.None, ScriptTiming timing = ScriptTiming.AfterFinalAc)
		=> new() { ImkAc = Imk, ImkSmi = ImkSmi, ImkSmc = Imk, OfflinePin = pin, FirstAc = first, Script = script, ScriptTiming = timing, Cda = false };

	private static StageResult Stage(LiveTransactionResult t, string name) => t.Read.Stages.Single(s => s.Name.StartsWith(name));

	[Fact]
	public void Clean_card_below_floor_limit_is_approved_offline_by_terminal_action_analysis()
	{
		var card = new Card();
		var o = Opts(card); o.FloorLimit = "000000010000"; o.TacOnline = "0000000000"; o.TacDenial = "0000000000";
		var t = LiveTransaction.Run(card, o, Keys(pin: "1234"));

		Assert.Equal("TC", t.Read.TerminalDecision);
		Assert.Contains(card.Received, a => a.StartsWith("80AE4000"));   // TC requested
		Assert.Equal("40", t.Cid1);
		Assert.True(t.ArqcVerified && t.TcVerified, string.Join("\n", t.Read.Trace));
		Assert.Equal(StageStatus.Pass, Stage(t, "Dynamic data authentication").Status);
		Assert.Equal(StageStatus.Pass, Stage(t, "Cardholder verification").Status);
		Assert.Contains("PIN verified", Stage(t, "Cardholder verification").Summary);
		Assert.Contains("410302", Stage(t, "Cardholder verification").Summary);   // CVM results: plaintext PIN, condition 03, successful
	}

	[Fact]
	public void Floor_limit_sets_the_TVR_bit_and_the_action_codes_send_it_online()
	{
		var card = new Card();
		var t = LiveTransaction.Run(card, Opts(card), Keys(pin: "1234"));   // floor limit 0, TAC-Online has the floor bit
		Assert.Equal("ARQC", t.Read.TerminalDecision);
		Assert.Contains("Transaction exceeds floor limit", Stage(t, "Terminal risk management").Summary);
		Assert.Contains(Stage(t, "Terminal action analysis").Evidence, l => l.Contains("TAC-Online") && l.Contains("floor limit"));
		Assert.True(t.ArqcVerified && t.TcVerified, string.Join("\n", t.Read.Trace));
	}

	[Fact]
	public void An_offline_AAC_decline_fails_the_transaction_but_a_requested_AAC_does_not()
	{
		var card = new Card { DeclineFirst = true };
		var t = LiveTransaction.Run(card, Opts(card), Keys(pin: "1234"));
		Assert.Equal("00", t.Cid1);
		var ac1 = t.Read.Stages.First(s => s.Name.StartsWith("First GENERATE AC"));
		Assert.Equal(StageStatus.Fail, ac1.Status);
		Assert.Contains("card returned AAC", ac1.Summary);
		Assert.Equal("FAIL", TransactionReport.Verdict(t.Read));

		var asked = new Card { LastOnlineAtc = "0000", Iac0E = "0000002000", Lcol = "01", Ucol = "02" };   // the terminal asks for the AAC
		var t2 = LiveTransaction.Run(asked, Opts(asked), Keys(pin: "1234"));
		Assert.Equal("00", t2.Cid1);
		Assert.NotEqual(StageStatus.Fail, t2.Read.Stages.First(s => s.Name.StartsWith("First GENERATE AC")).Status);
	}

	[Fact]
	public void Velocity_over_the_upper_limit_and_IAC_Denial_produce_an_AAC_request()
	{
		var card = new Card { LastOnlineAtc = "0000", Iac0E = "0000002000" };   // 6 offline > upper 10? no: new card + lower limit; make ATC far ahead
		card.Lcol = "01"; card.Ucol = "02";                                   // 6 offline transactions exceed both
		var t = LiveTransaction.Run(card, Opts(card), Keys(pin: "1234"));
		var trm = Stage(t, "Terminal risk management");
		Assert.Contains("Upper consecutive offline limit exceeded", trm.Summary);
		Assert.Contains("New card", trm.Summary);
		Assert.Equal("AAC", t.Read.TerminalDecision);
		Assert.Contains(card.Received, a => a.StartsWith("80AE0000"));
		Assert.Equal("00", t.Cid1);
		Assert.Equal(StageStatus.NotRun, Stage(t, "Issuer authentication").Status);
	}

	[Fact]
	public void Wrong_PIN_decrements_the_try_counter_and_fails_cardholder_verification()
	{
		var card = new Card();
		var t = LiveTransaction.Run(card, Opts(card), Keys(pin: "9999"));
		var cvm = Stage(t, "Cardholder verification");
		Assert.Equal(StageStatus.Fail, cvm.Status);
		Assert.Contains("Wrong PIN: 2 tries left", cvm.Summary);
		Assert.Contains("03 → 02", cvm.Summary);
		Assert.Contains(EmvCardReader.TvrText(t.Read.Tvr), b => b == "Cardholder verification not successful");
		Assert.Contains(card.Received, a => a.StartsWith("80AE") && a.Contains("410301"));   // CVM results in CDOL1: failed
	}

	[Fact]
	public void No_PIN_typed_is_reported_as_PIN_not_entered_and_the_card_is_not_touched()
	{
		var card = new Card();
		var t = LiveTransaction.Run(card, Opts(card), Keys());
		var cvm = Stage(t, "Cardholder verification");
		Assert.Equal(StageStatus.Warn, cvm.Status);
		Assert.Contains("none typed", cvm.Summary);
		Assert.DoesNotContain(card.Received, a => a.StartsWith("0020"));
		Assert.Contains(EmvCardReader.TvrText(t.Read.Tvr), b => b == "PIN not entered");
	}

	[Fact]
	public void When_the_CVM_wants_an_offline_PIN_and_none_was_typed_the_operator_is_asked()
	{
		var card = new Card();
		var opt = Opts(card);
		(bool Enciphered, string? Tries)? asked = null;
		opt.AskPin = (enciphered, tries) => { asked = (enciphered, tries); return "1234"; };
		var t = LiveTransaction.Run(card, opt, Keys());
		Assert.NotNull(asked);
		Assert.False(asked!.Value.Enciphered);                                  // plaintext offline PIN rule
		Assert.Contains(card.Received, a => a.StartsWith("0020008008241234"));   // the PIN given is verified
		Assert.Equal(StageStatus.Pass, Stage(t, "Cardholder verification").Status);
		Assert.Contains(t.Read.Trace, l => l.Contains("PIN entered by the operator (not shown)"));
	}

	[Fact]
	public void The_PIN_never_reaches_the_trace_the_stage_evidence_or_the_report()
	{
		var card = new Card();
		var opt = Opts(card);
		opt.AskPin = (_, _) => "1234";
		var t = LiveTransaction.Run(card, opt, Keys());
		Assert.Contains(card.Received, a => a.StartsWith("0020008008241234"));   // the card still gets the real PIN

		Assert.Contains(t.Read.Trace, l => l.Contains("002000800824****FFFFFFFFFF"));   // length and padding stay visible
		Assert.DoesNotContain(t.Read.Trace, l => l.Contains("241234"));
		Assert.DoesNotContain(t.Read.Stages.SelectMany(s => s.Evidence), l => l.Contains("241234"));

		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(TransactionReport.Build(t.Read, t, "x", opt, Keys())));
		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		Assert.DoesNotContain("241234", reader.ReadToEnd());
	}

	[Theory]
	[InlineData("0020008008241234FFFFFFFFFF", "002000800824****FFFFFFFFFF")]
	[InlineData("00200080082C123456789012FF", "00200080082C************FF")]
	[InlineData("0020008800801122", "0020008800801122")]                      // enciphered PIN: already protected
	[InlineData("80CA9F1700", "80CA9F1700")]
	public void Only_the_digits_of_a_plaintext_VERIFY_are_masked(string apdu, string shown)
		=> Assert.Equal(shown, EmvCardReader.MaskPlaintextPin(apdu));

	[Fact]
	public void A_prompted_PIN_is_kept_for_the_next_pass_only_after_the_card_accepts_it()
	{
		string? kept = null;
		var wrong = new Card();
		var opt = Opts(wrong);
		opt.AskPin = (_, _) => "9999";
		opt.PinAccepted = pin => kept = pin;
		LiveTransaction.Run(wrong, opt, Keys());
		Assert.Null(kept);                                                       // rejected: asked again on the other interface

		var right = new Card();
		var opt2 = Opts(right);
		opt2.AskPin = (_, _) => "1234";
		opt2.PinAccepted = pin => kept = pin;
		LiveTransaction.Run(right, opt2, Keys());
		Assert.Equal("1234", kept);
	}

	[Fact]
	public void A_skipped_PIN_prompt_is_PIN_not_entered_and_a_typed_PIN_is_not_asked_again()
	{
		var card = new Card();
		var opt = Opts(card);
		opt.AskPin = (_, _) => null;                                             // Skip
		var t = LiveTransaction.Run(card, opt, Keys());
		Assert.Contains(EmvCardReader.TvrText(t.Read.Tvr), b => b == "PIN not entered");
		Assert.DoesNotContain(card.Received, a => a.StartsWith("0020"));

		var card2 = new Card();
		var opt2 = Opts(card2);
		bool askedAgain = false;
		opt2.AskPin = (_, _) => { askedAgain = true; return "0000"; };
		LiveTransaction.Run(card2, opt2, Keys(pin: "1234"));
		Assert.False(askedAgain);
	}

	[Fact]
	public void The_selection_box_lets_the_PIN_be_left_empty_and_unticking_means_no_PIN()
	{
		var keys = new LiveTransactionOptions { ImkAc = Imk };
		using var dlg = new TransactionPlanForm("Scripted", keys, "Auto", "No script", new PlanFacts { OfflinePinRequired = true, PinTryCounter = 3 });
		dlg.Set(new TransactionPlan { OfflinePin = true, Pin = "" });
		Assert.True(dlg.Validate(), dlg.Problem);                                   // empty: asked during the transaction
		dlg.Plan.ApplyTo(keys);
		Assert.True(keys.AskPin);
		dlg.Set(new TransactionPlan { OfflinePin = false });
		Assert.True(dlg.Validate());
		var k2 = new LiveTransactionOptions();
		dlg.Plan.ApplyTo(k2);
		Assert.False(k2.AskPin);                                                    // unticked on purpose
		Assert.True(new PinPromptForm("x").Accept("2468") );
		Assert.Contains("PIN tries left: 3", PinPromptForm.Message(false, "03"));
	}

	[Fact]
	public void Application_usage_control_and_version_mismatch_set_TVR_bits()
	{
		var card = new Card { Auc = "0000" };
		var o = Opts(card); o.Terminal["9F09"] = "0001";
		var r = EmvCardReader.Read(card, o);
		var pr = r.Stages.Single(s => s.Name == "Processing restrictions");
		Assert.Equal(StageStatus.Warn, pr.Status);
		Assert.Contains(EmvCardReader.TvrText(r.Tvr), b => b == "Requested service not allowed for card product");
		Assert.Contains(EmvCardReader.TvrText(r.Tvr), b => b == "ICC and terminal application versions differ");
	}

	[Fact]
	public void Unable_to_go_online_completes_with_the_default_action_and_no_issuer_data()
	{
		var card = new Card();
		var o = Opts(card); o.TacDefault = "0000000000";
		var t = LiveTransaction.Run(card, o, Keys(pin: "1234", first: FirstAcChoice.ArqcUnableToGoOnline));
		Assert.Equal("80", t.Cid1);
		Assert.DoesNotContain(card.Received, a => a.StartsWith("0082"));
		Assert.Equal(StageStatus.NotRun, Stage(t, "Issuer authentication").Status);
		var second = Stage(t, "Second GENERATE AC (unable to go online)");
		Assert.Equal(StageStatus.Pass, second.Status);
		Assert.Contains("Default action TC", second.Summary);
		Assert.True(t.TcVerified);
	}

	[Fact]
	public void Script_before_the_final_GENERATE_AC_is_sent_between_ARPC_and_the_TC()
	{
		var card = new Card();
		var t = LiveTransaction.Run(card, Opts(card), Keys(pin: "1234", script: ScriptChoice.PinUnblock, timing: ScriptTiming.BeforeFinalAc));
		int script = card.Received.FindIndex(a => a.StartsWith("8424"));
		int extAuth = card.Received.FindIndex(a => a.StartsWith("0082"));
		int secondAc = card.Received.FindLastIndex(a => a.StartsWith("80AE"));
		Assert.True(extAuth < script && script < secondAc, string.Join("\n", card.Received));
		Assert.True(t.ScriptAccepted);
		Assert.Contains(t.Read.Stages, s => s.Name == "Issuer script (before final GENERATE AC)" && s.Status == StageStatus.Pass);
	}

	[Fact]
	public void DDA_and_PIN_encipherment_helpers_round_trip()
	{
		var (mod, priv) = Key(1024);
		var icc = new RsaPublicKey { ModulusHex = mod, ExponentHex = "03" };
		string sig = EmvCertificates.BuildDda(mod, priv, "01020304", "264A4E88");
		Assert.True(EmvCertificates.VerifyDda(icc, sig, "264A4E88").Verified);
		Assert.False(EmvCertificates.VerifyDda(icc, sig, "00000000").Verified);
		string enc = EmvCertificates.EncipherPin(icc, "241234FFFFFFFFFF", "0102030405060708");
		Assert.Equal(mod.Length, enc.Length);
	}
}
