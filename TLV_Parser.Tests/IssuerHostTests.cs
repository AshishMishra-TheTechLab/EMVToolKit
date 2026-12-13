using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The issuer behind the test host: card records, status, PIN (Visa PVV and
// IBM 3624), ATC, rules, balance and limits. Synthetic test cards (PAN
// 4761340000000019), test keys, and a temporary issuer store per test.
public class IssuerHostTests
{
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private const string Pvk = "0123456789ABCDEF0F1E2D3C4B5A6978";
	private const string Pan = "4761340000000019";

	private static KeyProfileStore Keys()
	{
		var s = KeyProfileStore.Load(Path.Combine(Path.GetTempPath(), "tlv-keys-" + Guid.NewGuid().ToString("N") + ".json"));
		s.Profiles.Add(new KeyProfile { Name = "Test Visa", Scheme = "Visa", Bins = { "476134" }, ImkAc = Imk, Pvk = Pvk });
		return s;
	}

	private static (IssuerStore Store, IssuerBin Bin, IssuerCard Card) Issuer(PinMethod method = PinMethod.VisaPvv, long balance = 100000)
	{
		var s = IssuerStore.Load(Path.Combine(Path.GetTempPath(), "tlv-issuer-" + Guid.NewGuid().ToString("N") + ".json"));
		var bin = new IssuerBin { Bin = "476134", Name = "Test Visa debit", PinMethod = method };
		var card = new IssuerCard { Pan = Pan, Psn = "01", Balance = balance };
		s.Config.Bins.Add(bin); s.Config.Cards.Add(card);
		return (s, bin, card);
	}

	// The scripted test cards start from the same ATC every run; a real card's
	// ATC only goes up, so the issuer's replay check is reset between runs.
	private static void FreshAtc(IssuerStore issuer) { foreach (var c in issuer.Config.Cards) c.LastAtc = -1; }

	private static TerminalOutcome Purchase(IssuerStore issuer, long amount = 12345, TxnType type = TxnType.Purchase, bool freshAtc = true)
	{
		if (freshAtc) FreshAtc(issuer);
		var (card, opt) = CdaAndLogTests.CardAndOptions();
		return TerminalEngine.Run(card, new TerminalRequest { Type = type, AmountMinor = amount, Interface = ReadInterface.Contact }, Keys(), opt.CaLookup, issuer: issuer);
	}

	private static TerminalOutcome PinRun(IssuerStore issuer, string pin, long amount = 8888)
	{
		FreshAtc(issuer);
		var card = new TerminalStageTests.Card { CvmRules = "4203" + "1F00" };
		return TerminalEngine.Run(card, new TerminalRequest { AmountMinor = amount, Interface = ReadInterface.Contact }, Keys(),
			(rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null, askOnlinePin: () => pin, issuer: issuer);
	}

	[Fact]
	public void An_approved_purchase_is_checked_debited_and_logged()
	{
		var (s, _, card) = Issuer();
		var o = Purchase(s);
		Assert.True(o.Approved, o.Reason);
		Assert.Equal("00", o.ResponseCode);
		Assert.NotNull(o.Issuer);
		foreach (var check in new[] { "Card range", "Card on file", "Card status", "Expiry", "Cryptogram", "ATC", "Card range rules", "Funds", "Daily limits" })
			Assert.Contains(o.Issuer!.Checks, c => c.Ok && c.Check == check);
		Assert.Equal(100000 - 12345, card.Balance);
		var log = Assert.Single(s.Config.Log);
		Assert.Equal("00", log.Rc); Assert.Equal(-12345, log.Posted); Assert.Equal("0200 / 0210", log.Mti);
		Assert.DoesNotContain(Pan, log.MaskedPan);
		Assert.Contains("ISSUER CHECKS", TransactionSteps.Text(TransactionSteps.Build(o)));
		// The issuer store on disk keeps the PAN encrypted.
		Assert.DoesNotContain(Pan, File.ReadAllText(s.FilePath));
		Assert.Equal(Pan, IssuerStore.Load(s.FilePath).Config.Cards[0].Pan);
	}

	[Fact]
	public void The_issuer_declines_and_the_card_is_asked_for_an_AAC()
	{
		var (s, bin, card) = Issuer(balance: 1000);
		bin.PinMethod = PinMethod.None;
		s.Config.DeclineUncheckedPin = false;
		var o = PinRun(s, "", 12345);                                              // a card that follows the terminal's request
		Assert.False(o.Approved);
		Assert.Equal("51", o.ResponseCode);
		Assert.Contains("Funds", o.Reason);
		Assert.Equal("00", o.Txn!.Cid2.Substring(0, 2));                         // AAC on the second GENERATE AC
		Assert.Contains(o.Txn.Read.Trace, l => l.Contains("requests an AAC"));
		Assert.Equal(1000, card.Balance);                                          // nothing posted
		Assert.Equal("51", o.Messages[1].Fields.Single(f => f.De == 39).Value);
		Assert.DoesNotContain(o.Messages[1].Fields, f => f.De == 38);
	}

	[Theory]
	[InlineData(CardStatus.Lost, "41")]
	[InlineData(CardStatus.Stolen, "43")]
	[InlineData(CardStatus.Blocked, "62")]
	public void Card_status_decides_the_response_code(CardStatus status, string rc)
	{
		var (s, _, card) = Issuer();
		card.Status = status;
		Assert.Equal(rc, Purchase(s).ResponseCode);
	}

	[Fact]
	public void A_card_not_on_file_is_declined_14_unless_the_range_approves_unknown_cards()
	{
		var (s, bin, _) = Issuer();
		s.Config.Cards.Clear();
		Assert.Equal("14", Purchase(s).ResponseCode);
		bin.ApproveUnknownCards = true;
		Assert.True(Purchase(s).Approved);
	}

	[Fact]
	public void Daily_limit_and_ATC_replay_are_enforced()
	{
		var (s, _, card) = Issuer(balance: 10000000);
		card.DailyPurchaseLimit = 20000;
		Assert.True(Purchase(s, 15000).Approved);
		var second = Purchase(s, 15000);
		Assert.Equal("61", second.ResponseCode);

		var (s2, _, card2) = Issuer();
		card2.LastAtc = 0xFFFF;                                                    // the issuer saw a later ATC already
		var replay = Purchase(s2, freshAtc: false);
		Assert.Equal("05", replay.ResponseCode);
		Assert.Contains("ATC", replay.Reason);
	}

	[Fact]
	public void Online_PIN_is_checked_against_the_PVV_with_a_try_counter()
	{
		var (s, bin, card) = Issuer();
		Assert.Equal("", IssuerHost.SetPin(bin, card, "4826", Pvk));
		Assert.Equal(4, card.Pvv.Length);

		var right = PinRun(s, "4826");
		Assert.Equal("VERIFIED (PVV)", right.HostPin);
		Assert.NotEqual("55", right.ResponseCode);
		Assert.Contains(right.Issuer!.Checks, c => c.Check == "PIN block (DE 52)");

		Assert.Equal("55", PinRun(s, "1234").ResponseCode);
		Assert.Equal("55", PinRun(s, "7777").ResponseCode);
		var third = PinRun(s, "0000");
		Assert.Equal("75", third.ResponseCode);                                    // 3 of 3 tries
		Assert.Equal("75", PinRun(s, "4826").ResponseCode);                        // blocked until reset
		card.PinTries = 0;
		Assert.Equal("VERIFIED (PVV)", PinRun(s, "4826").HostPin);
		Assert.Equal(0, card.PinTries);
		Assert.DoesNotContain("4826", File.ReadAllText(s.FilePath));
	}

	[Fact]
	public void IBM_3624_offset_verifies_the_PIN()
	{
		var (s, bin, card) = Issuer(PinMethod.Ibm3624);
		Assert.Equal("", IssuerHost.SetPin(bin, card, "2580", Pvk));
		Assert.Equal(4, card.PinOffset.Length);
		Assert.True(IssuerHost.VerifyPin(bin, card, Pan, null, "2580", Pvk).Ok);
		Assert.False(IssuerHost.VerifyPin(bin, card, Pan, null, "2581", Pvk).Ok);
		Assert.Equal("VERIFIED (IBM 3624)", PinRun(s, "2580").HostPin);
		Assert.Equal("55", PinRun(s, "1111").ResponseCode);
	}

	[Fact]
	public void A_PIN_the_issuer_cannot_check_is_declined()
	{
		var (s, _, _) = Issuer();                                                 // no PVV set, the test card has no track 2
		var o = PinRun(s, "4826");
		Assert.Equal("55", o.ResponseCode);
		Assert.StartsWith("NOT CHECKED", o.HostPin);
	}

	[Fact]
	public void PIN_block_format_0_round_trips()
	{
		string block = IssuerHost.PinBlock0("1234", Pan);
		Assert.Equal("041227BFFFFFFFFE", block);                                   // 041234FFFFFFFFFF xor 0000134000000001
		Assert.Equal("1234", IssuerHost.PinFromBlock0(block, Pan));
	}

	[Fact]
	public void Void_restores_the_balance_and_completion_turns_the_hold_into_a_debit()
	{
		var (s, _, card) = Issuer();
		var p = Purchase(s, 5000);
		Assert.Equal(95000, card.Balance);
		var v = TerminalEngine.Void(p, new TerminalRequest { Type = TxnType.Void }, s);
		Assert.True(v.Approved);
		Assert.Equal(100000, card.Balance);

		var pre = Purchase(s, 30000, TxnType.PreAuth);
		Assert.True(pre.Approved, pre.Reason);
		Assert.Equal(30000, card.Held);
		Assert.Equal(70000, card.Available);
		var c = TerminalEngine.Complete(pre, new TerminalRequest { Type = TxnType.Completion, AmountMinor = 25000 }, s);
		Assert.True(c.Approved, c.Reason);
		Assert.Equal(0, card.Held);
		Assert.Equal(75000, card.Balance);
	}

	[Fact]
	public void Balance_inquiry_returns_the_balance_in_DE_54()
	{
		var (s, _, _) = Issuer(balance: 123456);
		var o = Purchase(s, 0, TxnType.Balance);
		Assert.True(o.Approved, o.Reason);
		var de54 = o.Messages[1].Fields.Single(f => f.De == 54);
		Assert.EndsWith("C000000123456", de54.Value);
		Assert.Contains("1234.56", o.Reason);
	}

	[Fact]
	public void Add_card_to_issuer_puts_the_card_and_its_range_on_file()
	{
		var s = IssuerStore.Load(Path.Combine(Path.GetTempPath(), "tlv-issuer-" + Guid.NewGuid().ToString("N") + ".json"));
		var first = Purchase(s);
		Assert.Contains("put on file", IssuerHost.AddCard(s, first));
		var card = Assert.Single(s.Config.Cards);
		Assert.Equal(Pan, card.Pan);
		Assert.Equal("476134", Assert.Single(s.Config.Bins).Bin);
		Assert.Contains("already on file", IssuerHost.AddCard(s, first));
		Assert.True(Purchase(s).Approved);                                         // now the issuer checks it
		Assert.Single(s.Config.Log);
	}

	[Fact]
	public void A_BIN_without_issuer_setup_keeps_the_cryptogram_only_host()
	{
		var s = IssuerStore.Load(Path.Combine(Path.GetTempPath(), "tlv-issuer-" + Guid.NewGuid().ToString("N") + ".json"));
		var o = Purchase(s);
		Assert.True(o.Approved, o.Reason);
		Assert.Null(o.Issuer);
		Assert.Empty(s.Config.Log);
	}

	[Fact]
	public void Set_up_issuer_from_the_card_turns_an_unchecked_PIN_decline_into_a_real_PIN_check()
	{
		var issuer = IssuerStore.Load(Path.Combine(Path.GetTempPath(), "tlv-issuer-" + Guid.NewGuid().ToString("N") + ".json"));
		var keys = KeyProfileStore.Load(Path.Combine(Path.GetTempPath(), "tlv-keys-" + Guid.NewGuid().ToString("N") + ".json"));
		TerminalOutcome Run(string pin)
		{
			FreshAtc(issuer);
			var card = new TerminalStageTests.Card { CvmRules = "4203" + "1F00" };
			return TerminalEngine.Run(card, new TerminalRequest { AmountMinor = 5555, Interface = ReadInterface.Contact, TestImkAc = Imk }, keys,
				(rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null, askOnlinePin: () => pin, issuer: issuer);
		}

		var before = Run("4826");                                                   // IMK typed on the terminal, no issuer, no PVK
		Assert.Equal("55", before.ResponseCode);
		Assert.StartsWith("NOT CHECKED", before.HostPin);

		var lines = IssuerHost.SetUpFromCard(issuer, keys, before, Pvk, "4826", 250000);
		Assert.Contains(lines, l => l.StartsWith("Card range 476134"));
		Assert.Contains(lines, l => l.StartsWith("Test PIN set"));
		var profile = Assert.Single(keys.Profiles);
		Assert.Equal(Imk, profile.ImkAc);                                           // the terminal's IMK kept in the profile
		Assert.Equal(Pvk, profile.Pvk);
		Assert.Equal(2500.00m, Assert.Single(issuer.Config.Cards).Balance / 100m);
		Assert.All(lines, l => { Assert.DoesNotContain(Pan, l); Assert.DoesNotContain("4826", l); Assert.DoesNotContain(Pvk, l); });

		var right = Run("4826");
		Assert.True(right.Approved, right.Reason);
		Assert.Equal("VERIFIED (PVV)", right.HostPin);
		Assert.Equal(250000 - 5555, issuer.Config.Cards[0].Balance);
		Assert.Equal("55", Run("1234").ResponseCode);
	}

	[Fact]
	public void Set_up_issuer_with_only_a_test_PIN_generates_a_test_PVK()
	{
		var issuer = IssuerStore.Load(Path.Combine(Path.GetTempPath(), "tlv-issuer-" + Guid.NewGuid().ToString("N") + ".json"));
		var keys = KeyProfileStore.Load(Path.Combine(Path.GetTempPath(), "tlv-keys-" + Guid.NewGuid().ToString("N") + ".json"));
		TerminalOutcome Run(string pin)
		{
			FreshAtc(issuer);
			var card = new TerminalStageTests.Card { CvmRules = "4203" + "1F00" };
			return TerminalEngine.Run(card, new TerminalRequest { AmountMinor = 5555, Interface = ReadInterface.Contact, TestImkAc = Imk }, keys,
				(rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null, askOnlinePin: () => pin, issuer: issuer);
		}
		var lines = IssuerHost.SetUpFromCard(issuer, keys, Run("2468"), "", "2468", null);
		Assert.Contains(lines, l => l.StartsWith("No PVK given: a random test PVK"));
		Assert.Equal(32, keys.Profiles[0].Pvk.Length);
		Assert.DoesNotContain(keys.Profiles[0].Pvk, string.Join(" ", lines));
		Assert.True(Run("2468").Approved);
		Assert.Equal("55", Run("1357").ResponseCode);
	}
}
