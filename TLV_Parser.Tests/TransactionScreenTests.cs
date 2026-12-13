using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The Transaction screen's terminal: synthetic test card (PAN 4761340000000019,
// test IMK) and a temporary key profile store; no real cards or keys.
public class TransactionScreenTests
{
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";

	private static KeyProfileStore Store(string? imk, string bin = "476134")
	{
		var s = KeyProfileStore.Load(Path.Combine(Path.GetTempPath(), "tlv-txn-" + Guid.NewGuid().ToString("N") + ".json"));
		if (imk != null) s.Profiles.Add(new KeyProfile { Name = "Test Visa", Scheme = "Visa", Bins = { bin }, ImkAc = imk });
		return s;
	}

	private static TerminalOutcome Run(KeyProfileStore store, TerminalRequest? req = null)
	{
		var (card, opt) = CdaAndLogTests.CardAndOptions();
		return TerminalEngine.Run(card, req ?? new TerminalRequest { AmountMinor = 12345, Interface = ReadInterface.Contact }, store, opt.CaLookup);
	}

	[Fact]
	public void A_purchase_with_the_right_issuer_keys_is_approved_online()
	{
		var o = Run(Store(Imk));
		Assert.True(o.Approved, o.Reason);
		Assert.Equal("APPROVED", o.Result);
		Assert.Equal("00", o.ResponseCode);
		Assert.Matches("^[0-9]{6}$", o.AuthCode);
		Assert.Equal("Test Visa", o.KeyProfile);
		Assert.Equal("CHIP", o.Entry);
		Assert.Equal("40", o.Txn!.Cid2);
	}

	[Fact]
	public void An_online_purchase_sends_a_0200_with_bitmap_and_DEs_and_gets_a_0210()
	{
		var o = Run(Store(Imk));
		Assert.Equal(new[] { "0200", "0210" }, o.Messages.Select(m => m.Mti));
		var rq = o.Messages[0]; var rs = o.Messages[1];
		foreach (int de in new[] { 2, 3, 4, 7, 11, 12, 13, 14, 22, 37, 41, 42, 49, 55 }) Assert.True(rq.Fields.Any(f => f.De == de), "DE " + de + " missing; has " + string.Join(",", rq.Bits));
		Assert.Equal("000000", rq.Fields.Single(f => f.De == 3).Value);
		Assert.Equal("000000012345", rq.Fields.Single(f => f.De == 4).Value);
		Assert.Equal("051", rq.Fields.Single(f => f.De == 22).Value);
		// Bitmap: bit n set exactly for the DEs present, no secondary bitmap.
		Assert.False(rq.HasSecondary);
		ulong bm = Convert.ToUInt64(rq.PrimaryBitmap, 16);
		for (int b = 1; b <= 64; b++) Assert.Equal(rq.Fields.Any(f => f.De == b), (bm & (1UL << (64 - b))) != 0);
		// DE 55 carries the ARQC and the terminal data the card signed.
		var icc = rq.Fields.Single(f => f.De == 55);
		Assert.Contains(icc.Tlv, t => t.Tag == "9F26" && t.Value == o.Txn!.Arqc);
		Assert.Contains(icc.Tlv, t => t.Tag == "9F27" && t.Value == "80");
		Assert.Contains(icc.Tlv, t => t.Tag == "9F37");
		Assert.StartsWith("9F2608" + o.Txn!.Arqc, icc.Value);
		// Response: approval code, RC 00 and the ARPC in tag 91.
		Assert.Equal(o.AuthCode, rs.Fields.Single(f => f.De == 38).Value);
		Assert.Equal("00", rs.Fields.Single(f => f.De == 39).Value);
		Assert.Contains(rs.Fields.Single(f => f.De == 55).Tlv, t => t.Tag == "91" && t.Value == o.Txn.IssuerAuthData);
		Assert.Equal(rq.Fields.Single(f => f.De == 11).Value, rs.Fields.Single(f => f.De == 11).Value);
		// Never the full PAN; track 2 masks only the PAN.
		var text = string.Join(Environment.NewLine, o.Messages.SelectMany(Iso8583.Lines));
		Assert.DoesNotContain("4761340000000019", text);
		Assert.Contains("47613400XXXX0019", text);
		Assert.Equal("47613400XXXX0019D31122010000000000", Sensitive.Value("57", "4761340000000019D31122010000000000F"));   // DE 35 when the card has a track 2
		Assert.Contains("HOST MESSAGES (ISO 8583", TransactionSteps.Text(TransactionSteps.Build(o)));
		Assert.Contains("STAN", o.Receipt);
	}

	[Fact]
	public void Wrong_keys_get_a_0210_with_RC_05_and_a_void_sends_a_0400_with_DE_90()
	{
		var bad = Run(Store("00112233445566778899AABBCCDDEEFF"));
		Assert.Equal("05", bad.Messages[1].Fields.Single(f => f.De == 39).Value);
		Assert.DoesNotContain(bad.Messages[1].Fields, f => f.De == 38);

		var ok = Run(Store(Imk));
		var v = TerminalEngine.Void(ok, new TerminalRequest { Type = TxnType.Void });
		Assert.Equal(new[] { "0400", "0410" }, v.Messages.Select(m => m.Mti));
		var rev = v.Messages[0];
		Assert.True(rev.HasSecondary);
		Assert.Contains(1, rev.Bits);
		Assert.StartsWith("0200" + ok.Stan, rev.Fields.Single(f => f.De == 90).Value);
		Assert.Equal(ok.Rrn, rev.Fields.Single(f => f.De == 37).Value);
		Assert.Equal(42, rev.Fields.Single(f => f.De == 90).Value.Length);
	}

	[Fact]
	public void Wrong_issuer_keys_decline_at_the_host()
	{
		var o = Run(Store("00112233445566778899AABBCCDDEEFF"));
		Assert.False(o.Approved);
		Assert.Equal("05", o.ResponseCode);
		Assert.Contains("ARQC does not verify", o.Reason);
	}

	[Fact]
	public void No_key_profile_for_the_BIN_declines_with_a_clear_reason()
	{
		var o = Run(Store(Imk, bin: "999999"));
		Assert.False(o.Approved);
		Assert.Contains("No issuer keys", o.Reason);
	}

	[Fact]
	public void The_receipt_masks_the_PAN_and_shows_the_amount_and_result()
	{
		var o = Run(Store(Imk));
		Assert.DoesNotContain("4761340000000019", o.Receipt);
		Assert.Contains("47613400XXXX0019", o.Receipt);
		Assert.Contains("123.45", o.Receipt);
		Assert.Contains("APPROVED", o.Receipt);
		Assert.Contains("PURCHASE", o.Receipt);
		Assert.DoesNotContain(Imk, o.Receipt);
	}

	[Fact]
	public void The_transaction_type_sets_9C_and_the_cashback_amount_9F03()
	{
		var o = Run(Store(Imk), new TerminalRequest { Type = TxnType.Cashback, AmountMinor = 10000, CashbackMinor = 5000, Interface = ReadInterface.Contact });
		Assert.Equal("09", o.Options.Terminal["9C"]);
		Assert.Equal("000000005000", o.Options.Terminal["9F03"]);
		Assert.Equal("000000015000", o.Options.Amount);
		Assert.Contains("CASHBACK", o.Receipt);

		var refund = Run(Store(Imk), new TerminalRequest { Type = TxnType.Refund, AmountMinor = 500, Interface = ReadInterface.Contact });
		Assert.Equal("20", refund.Options.Terminal["9C"]);
		Assert.Equal("000000000000", refund.Options.Terminal["9F03"]);
	}

	[Fact]
	public void The_screen_shows_the_menu_and_takes_the_amount_from_the_keypad()
	{
		var screen = new TransactionScreen { KeyStore = Store(Imk) };
		Assert.Contains("ENTER AMOUNT", screen.DisplayText);          // ready for a sale, like a POS
		Assert.Contains("PURCHASE", screen.DisplayText);
		screen.Press("*");
		Assert.Contains("SELECT TRANSACTION", screen.DisplayText);
		Assert.Contains("9  Quasi-cash", screen.DisplayText);
		screen.Press("0");
		Assert.Contains("PIN unblock", screen.DisplayText);
		screen.Press("0");
		screen.Press("3");                                   // purchase + cashback
		foreach (var k in new[] { "1", "0", "0", "0", "0" }) screen.Press(k);
		Assert.Contains("100.00", screen.DisplayText);
		screen.Press("CLEAR");
		Assert.Contains("10.00", screen.DisplayText);
		screen.Press("0");
		screen.Press("ENTER");
		Assert.Contains("ENTER CASHBACK", screen.DisplayText);
		screen.Press("CANCEL");
		Assert.Contains("ENTER AMOUNT", screen.DisplayText);
		screen.Press("CANCEL");
		Assert.Contains("SELECT TRANSACTION", screen.DisplayText);
	}

	[Fact]
	public void Every_type_sends_its_transaction_type_code()
	{
		Assert.Equal("31", TerminalEngine.TypeCode(TxnType.Balance));
		Assert.Equal("11", TerminalEngine.TypeCode(TxnType.QuasiCash));
		Assert.Equal("21", TerminalEngine.TypeCode(TxnType.Deposit));
		Assert.Equal("01", TerminalEngine.TypeCode(TxnType.Cash));
		Assert.Equal("00", TerminalEngine.TypeCode(TxnType.PreAuth));
		Assert.False(TerminalEngine.NeedsCard(TxnType.Void));
		Assert.False(TerminalEngine.NeedsCard(TxnType.Completion));

		var bal = Run(Store(Imk), new TerminalRequest { Type = TxnType.Balance, AmountMinor = 999, Interface = ReadInterface.Contact });
		Assert.Equal("31", bal.Options.Terminal["9C"]);
		Assert.Equal("000000000000", bal.Options.Amount);   // a balance inquiry carries no amount
		Assert.True(bal.Approved, bal.Reason);
		Assert.Contains("N/A (test host)", bal.Receipt);
	}

	[Fact]
	public void A_refund_asks_the_card_for_an_AAC_and_is_accepted()
	{
		var o = Run(Store(Imk), new TerminalRequest { Type = TxnType.Refund, AmountMinor = 500, Interface = ReadInterface.Contact });
		Assert.Equal(FirstAcChoice.Aac, o.Keys.FirstAc);
		Assert.True(o.Approved, o.Reason);
		Assert.Contains("-AED 5.00", o.Receipt);
	}

	[Fact]
	public void A_void_reverses_the_last_approved_transaction_once()
	{
		var screen = new TransactionScreen { KeyStore = Store(Imk) };
		var purchase = Run(Store(Imk));
		screen.Finish(purchase, "AED 123.45");

		screen.Select(TxnType.Void);
		Assert.Contains("VOID", screen.DisplayText);
		Assert.Contains(purchase.AuthCode, screen.DisplayText);
		screen.Press("ENTER");
		Assert.Equal("VOIDED", screen.History[0].Result);
		Assert.True(purchase.Voided);
		Assert.Contains("-AED 123.45", screen.History[0].Receipt);

		screen.Press("ENTER");                               // back to the menu
		screen.Select(TxnType.Void);
		Assert.Contains("NO TRANSACTION TO VOID", screen.DisplayText);
	}

	[Fact]
	public void A_pre_authorisation_is_completed_up_to_the_held_amount()
	{
		var pre = Run(Store(Imk), new TerminalRequest { Type = TxnType.PreAuth, AmountMinor = 20000, Interface = ReadInterface.Contact });
		Assert.True(pre.Approved, pre.Reason);
		Assert.Contains("HELD", pre.Receipt);

		Assert.False(TerminalEngine.Complete(pre, new TerminalRequest { Type = TxnType.Completion, AmountMinor = 25000 }).Approved);

		var screen = new TransactionScreen { KeyStore = Store(Imk) };
		screen.Select(TxnType.Completion);
		Assert.Contains("NO OPEN PRE-AUTH", screen.DisplayText);
		screen.Press("ENTER");
		screen.Finish(pre, "AED 200.00");
		screen.Press("ENTER");
		screen.Select(TxnType.Completion);
		Assert.Contains("200.00", screen.DisplayText);       // the held amount is offered
		screen.Press("CLEAR");                               // 20.00
		screen.Press("ENTER");
		Assert.Equal("APPROVED", screen.History[0].Result);
		Assert.Equal(TxnType.Completion, screen.History[0].Request.Type);
		Assert.True(pre.Completed);
	}

	[Fact]
	public void The_PIN_is_entered_on_the_terminal_keypad_and_never_shown()
	{
		var screen = new TransactionScreen { KeyStore = Store(Imk) };
		var pin = Task.Factory.StartNew(() => screen.AskPin("AED 1.00", false, "03"), TaskCreationOptions.LongRunning);
		var until = DateTime.Now.AddSeconds(30);
		while (!screen.DisplayText.Contains("ENTER PIN") && DateTime.Now < until) Thread.Sleep(10);
		foreach (var k in new[] { "1", "2", "3", "4" }) screen.Press(k);
		Assert.Contains("****", screen.DisplayText);
		Assert.DoesNotContain("1234", screen.DisplayText);
		screen.Press("ENTER");
		Assert.Equal("1234", pin.Result);

		var bypass = Task.Factory.StartNew(() => screen.AskPin("AED 1.00", false, null), TaskCreationOptions.LongRunning);
		until = DateTime.Now.AddSeconds(30);
		while (!screen.DisplayText.Contains("ENTER PIN") && DateTime.Now < until) Thread.Sleep(10);
		screen.Press("CANCEL");
		Assert.Null(bypass.Result);
	}

	[Fact]
	public void A_PIN_unblock_runs_online_and_reports_the_script_result()
	{
		var o = Run(Store(Imk), new TerminalRequest { Type = TxnType.PinUnblock, Interface = ReadInterface.Contact });
		Assert.Equal(ScriptChoice.PinUnblock, o.Keys.Script);
		Assert.True(o.Txn!.ArqcVerified);
		Assert.False(o.Approved);                            // the test card rejects scripts (6A82)
		Assert.Contains("rejected the issuer script", o.Reason);
	}

	[Fact]
	public void Without_issuer_keys_the_terminal_runs_host_unavailable_instead_of_stopping()
	{
		var o = Run(Store(null));
		Assert.True(o.Txn!.NoIssuerKeys);
		Assert.Equal("80", o.Txn.Cid1);                     // the card was asked and answered
		Assert.NotEqual("", o.Txn.Cid2);                    // completed with the default action, 8A = Z3
		Assert.Contains("host is unavailable", o.Reason);
		Assert.Equal(o.Txn.Cid2.StartsWith("4") ? "Y3" : "Z3", o.ResponseCode);

		var refund = Run(Store(null), new TerminalRequest { Type = TxnType.Refund, AmountMinor = 444, Interface = ReadInterface.Contact });
		Assert.True(refund.Approved, refund.Reason);         // a refund needs no issuer keys
	}

	[Fact]
	public void A_test_IMK_typed_on_the_terminal_is_used_when_no_profile_matches()
	{
		var o = Run(Store(null), new TerminalRequest { AmountMinor = 100, Interface = ReadInterface.Contact, TestImkAc = Imk });
		Assert.True(o.Approved, o.Reason);
		Assert.Contains("IMK typed on the terminal (KCV", o.KeyProfile);
		Assert.DoesNotContain(Imk, o.Receipt);
	}

	private sealed class DropsAtGpo : ICardTransport
	{
		private readonly ContactlessAndOdaTests.PayPassCard _inner = new();
		public string Name => _inner.Name; public string Atr => _inner.Atr;
		public byte[] Transmit(byte[] apdu) => HexUtil.Hex(apdu).StartsWith("80A8") ? new byte[] { 0x63, 0x00 } : _inner.Transmit(apdu);
		public void Dispose() { }
	}

	[Fact]
	public void A_contactless_reader_losing_the_card_asks_to_tap_again()
	{
		var o = TerminalEngine.Run(new DropsAtGpo(), new TerminalRequest { AmountMinor = 896, Interface = ReadInterface.Contactless }, Store(null), null);
		Assert.True(o.TapAgain);
		Assert.Equal("CARD READ ERROR", o.Result);
		Assert.Contains("hold the card flat", o.Reason);
		Assert.True(TerminalEngine.LostInField("GET PROCESSING OPTIONS failed with 6300."));
		Assert.False(TerminalEngine.LostInField("GET PROCESSING OPTIONS failed with 6985."));
		Assert.Equal("22", o.Options.Terminal["9F35"]);     // same terminal profile as the Card Reader
	}

	private sealed class RefusesGpo : ICardTransport
	{
		private readonly ContactlessAndOdaTests.PayPassCard _inner = new();
		public string Name => _inner.Name; public string Atr => _inner.Atr;
		public byte[] Transmit(byte[] apdu) => HexUtil.Hex(apdu).StartsWith("80A8") ? new byte[] { 0x69, 0x85 } : _inner.Transmit(apdu);
		public void Dispose() { }
	}

	[Fact]
	public void A_read_the_card_stops_at_GPO_is_a_failed_read_not_a_pass()
	{
		var ex = Assert.Throws<CardReadException>(() => EmvCardReader.Read(new RefusesGpo(), new ReadOptions { Interface = ReadInterface.Contactless, FullRead = true }));
		var r = ex.Partial;
		Assert.Contains(r.Stages, s => s.Name == "GPO and records" && s.Status == StageStatus.Fail && s.Summary.Contains("6985"));
		Assert.Equal("FAIL", TransactionReport.Verdict(r));
		Assert.Equal("FAIL", CardReaderForm.PassVerdict(new CardReaderForm.RunOutcome { Read = r }));

		Assert.Equal("FAIL", TransactionReport.Verdict(new CardReadResult()));   // nothing read at all
	}

	[Fact]
	public void A_failure_on_either_interface_fails_the_whole_run()
	{
		CardReadResult Pass(string iface, StageStatus gpo)
		{
			var r = new CardReadResult { Interface = iface, Aid = "A0000000041010" };
			r.Stages.Add(new StageResult { Name = "Application selection", Status = StageStatus.Pass });
			r.Stages.Add(new StageResult { Name = "GPO and records", Status = gpo, Summary = gpo == StageStatus.Fail ? "Read stopped: GET PROCESSING OPTIONS failed with 6985." : "" });
			return r;
		}
		Assert.Equal("PASS", TransactionReport.Verdict(InterfacePasses.Merge(Pass("contact", StageStatus.Pass), Pass("contactless", StageStatus.Pass))));
		Assert.Equal("FAIL", TransactionReport.Verdict(InterfacePasses.Merge(Pass("contact", StageStatus.Pass), Pass("contactless", StageStatus.Fail))));
		Assert.Equal("FAIL", TransactionReport.Verdict(InterfacePasses.Merge(Pass("contact", StageStatus.Fail), Pass("contactless", StageStatus.Pass))));
	}

	[Theory]
	[InlineData("", true)]
	[InlineData("6E46FE409DF704BCA75E7FF270B65E73", true)]
	[InlineData("6E46 FE40 9DF7 04BC A75E 7FF2 70B6 5E73", true)]                       // spaces ignored
	[InlineData("6E46FE409DF704BCA75E7FF270B65E736E46FE409DF704BC", true)]               // triple length
	[InlineData("6E46FE409DF704BCA75E7FF270B65E", false)]                                 // 30 hex
	[InlineData("6E46FE409DF704BCA75E7FF270B65E7311", false)]                             // 34 hex
	[InlineData("6E46FE409DF704BCA75E7FF270B65EZZ", false)]                               // not hex
	[InlineData("0123456789ABCDEF0123456789ABCDEF", false)]                               // K1 = K2
	public void IMK_fields_accept_only_double_or_triple_length_keys(string key, bool ok)
	{
		Assert.Equal(ok, KeyFieldCheck.Problem(key) == null);
		if (!ok && key.Length is not (32)) Assert.Contains("hex", KeyFieldCheck.Problem(key));
	}

	[Fact]
	public void A_bad_key_in_a_field_turns_its_label_red_with_the_reason()
	{
		using var box = new TextBox(); using var label = new Label { Text = "IMK-SMI" };
		KeyFieldCheck.Attach(box, label);
		Assert.Equal("IMK-SMI", label.Text);
		box.Text = "6E46FE409DF704BCA75E7FF270B65E";
		Assert.Contains("✘ 30 hex characters; must be 32 (double-length) or 48 (triple-length)", label.Text);
		box.Text = "6E46FE409DF704BCA75E7FF270B65E73";
		Assert.Equal("IMK-SMI  ✔ 16 bytes, KCV 944A44", label.Text);
		Assert.DoesNotContain("6E46", label.Text);
	}

	private static TerminalOutcome OnlinePinRun(Func<string?> pin)
	{
		var card = new TerminalStageTests.Card { CvmRules = "4203" + "1F00" };   // online PIN, else no CVM
		return TerminalEngine.Run(card, new TerminalRequest { AmountMinor = 8888, Interface = ReadInterface.Contact }, Store(Imk),
			(rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null, askOnlinePin: pin);
	}

	[Fact]
	public void An_online_PIN_rule_asks_for_the_PIN_on_the_terminal()
	{
		int asked = 0;
		var o = OnlinePinRun(() => { asked++; return "4826"; });
		Assert.Equal(1, asked);
		Assert.Equal("NOT CHECKED (no PVK in the key profile)", o.HostPin);
		Assert.Equal("ONLINE PIN NOT CHECKED (no PVK in the key profile)", o.Cvm);
		Assert.False(o.Approved);                                // a PIN the host cannot check is never approved silently
		Assert.Equal("55", o.ResponseCode);
		Assert.Equal(0x04, Convert.ToByte(o.Txn!.Read.Tvr.Substring(4, 2), 16) & 0x0C);   // online PIN entered, not "not entered"
		Assert.True(!o.Txn.Read.Trace.Any(l => l.Contains("4826")), string.Join(" || ", o.Txn.Read.Trace.Where(l => l.Contains("4826"))));

		var bypass = OnlinePinRun(() => null);
		Assert.Equal("PIN BYPASSED", bypass.Cvm);
		Assert.Equal(0x08, Convert.ToByte(bypass.Txn!.Read.Tvr.Substring(4, 2), 16) & 0x0C);   // PIN not entered; next rule (no CVM)
	}

	[Fact]
	public void The_host_checks_the_online_PIN_against_the_Visa_PVV()
	{
		const string pvk = "0123456789ABCDEFFEDCBA9876543210", pan = "4761340000000019";
		string pvv = EmvCrypto.Pvv(pan, '1', "1234", pvk);
		string track2 = pan + "D3012201" + "1" + pvv + "0000F";
		Assert.Equal("VERIFIED", TerminalEngine.HostPinCheck(track2, pvk, "1234"));
		Assert.Equal("INCORRECT", TerminalEngine.HostPinCheck(track2, pvk, "9999"));
		Assert.StartsWith("NOT VERIFIED", TerminalEngine.HostPinCheck(track2, "", "1234"));
		Assert.StartsWith("NOT VERIFIED", TerminalEngine.HostPinCheck(null, pvk, "1234"));
	}

	private static (TerminalOutcome O, int Asked) ContactlessCvm(string rules, long amount)
	{
		int asked = 0;
		var card = new TerminalStageTests.Card { CvmRules = rules };
		var o = TerminalEngine.Run(card, new TerminalRequest { AmountMinor = amount, Interface = ReadInterface.Contactless }, Store(Imk),
			(rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null, askPin: (_, _) => { asked++; return "1234"; }, askOnlinePin: () => { asked++; return "4826"; });
		return (o, asked);
	}

	[Fact]
	public void Contactless_asks_for_no_PIN_within_the_reader_CVM_limit()
	{
		var (below, askedBelow) = ContactlessCvm("4203" + "1F00", 8888);      // AED 88.88, limit AED 500.00
		Assert.Equal(0, askedBelow);
		Assert.Contains("within the reader CVM required limit", below.Txn!.Read.Stages.First(s => s.Name.StartsWith("Cardholder verification")).Summary);

		var (above, askedAbove) = ContactlessCvm("4203" + "1F00", 60000);     // AED 600.00: online PIN applies
		Assert.Equal(1, askedAbove);
		Assert.StartsWith("ONLINE PIN NOT CHECKED", above.Cvm);
		Assert.Equal("55", above.ResponseCode);

		var (offline, askedOffline) = ContactlessCvm("4103" + "1F00", 60000); // offline PIN is not a contactless CVM
		Assert.Equal(0, askedOffline);
	}

	[Fact]
	public void The_steps_show_the_whole_cycle_with_the_PAN_masked_and_keys_as_KCV()
	{
		var o = Run(Store(Imk));
		var steps = TransactionSteps.Build(o);
		string text = TransactionSteps.Text(steps);
		Assert.Contains("0. TERMINAL DATA", text);
		Assert.Contains("GET PROCESSING OPTIONS", text);
		Assert.Contains("FIRST GENERATE AC", text);
		Assert.Contains("80AE", text);                                   // the command itself
		Assert.Contains("Unpredictable number 9F37", text);
		Assert.Contains(steps, x => x.Kind == TransactionSteps.Kind.Section && x.Text.Contains("OUTCOME"));
		Assert.DoesNotContain("4761340000000019", text);
		Assert.Contains("47613400XXXX0019", text);
		Assert.True(!text.Contains("34000000001"), string.Join(" || ", text.Split(Environment.NewLine).Where(l => l.Contains("34000000001"))));   // no middle PAN digits, e.g. in the key derivation input
		Assert.DoesNotContain(Imk, text, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("KCV", text);

		var screen = new TransactionScreen { KeyStore = Store(Imk) };
		screen.Finish(o, "AED 123.45");
		Assert.Contains("FIRST GENERATE AC", screen.StepsText);
	}

	private static CardImage Image(string aid, params (string Tag, string Value)[] tags)
	{
		var img = new CardImage();
		img.Tags.Add(new TagOccurrence { Tag = "4F", Value = aid });
		foreach (var (t, v) in tags) img.Tags.Add(new TagOccurrence { Tag = t, Value = v });
		return img;
	}

	[Fact]
	public void Phone_wallets_are_recognised_from_the_form_factor_and_device_CVM()
	{
		var card = TerminalEngine.Wallet(Image("A0000000031010", ("9F6E", "00000000")));
		Assert.False(card.IsDevice);

		var phone = TerminalEngine.Wallet(Image("A0000000031010", ("9F6E", "03000000"), ("9F6C", "0080")));
		Assert.True(phone.IsDevice);
		Assert.Equal("Consumer mobile phone", phone.Device);
		Assert.True(phone.DeviceCvm);

		var mc = TerminalEngine.Wallet(Image("A0000000041010", ("9F6E", "07840000" + "3031")));
		Assert.True(mc.IsDevice);
		Assert.Equal("Mobile phone", mc.Device);
		Assert.False(TerminalEngine.Wallet(Image("A0000000041010", ("9F6E", "07840000" + "3030"))).IsDevice);
	}

	[Fact]
	public void The_screen_waits_for_a_card_and_logs_the_outcome()
	{
		var screen = new TransactionScreen { KeyStore = Store(Imk) };
		screen.SetAmount(2500);
		Assert.Contains("PURCHASE", screen.DisplayText);
		Assert.Contains("25.00", screen.DisplayText);

		var o = Run(Store(Imk));
		screen.Finish(o, "AED 123.45");
		Assert.Contains("APPROVED", screen.DisplayText);
		Assert.Single(screen.History);
	}
}
