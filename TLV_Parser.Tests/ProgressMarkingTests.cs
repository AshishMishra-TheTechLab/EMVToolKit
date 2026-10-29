using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The progress tree marks each failed step and failed check under its
// interface, the footer stays short, and the CPACE AID is known.
public class ProgressMarkingTests
{
	[Fact]
	public void Progress_window_Close_button_is_available_during_a_read()
	{
		using var progress = new TransactionProgressForm("Reading the card");
		var close = All(progress).OfType<Button>().Single(b => b.Text == "Close");
		Assert.True(close.Enabled);
	}

	[Fact]
	public void Failed_offline_test_parent_shows_the_exact_reason()
	{
		OnSta(() =>
		{
			using var progress = new TransactionProgressForm("Offline tests");
			progress.Step("PASS TEST CDA on 2nd GEN AC (contactless)");
			progress.Step("SECOND GENERATE AC — CDA");
			progress.Step("PASS RESULT FAIL");
			var result = new CardReadResult();
			result.OfflineTests.Add(new OfflineTestResult
			{
				Name = "CDA on 2nd GEN AC",
				Interface = "contactless",
				Status = StageStatus.Fail,
				Summary = "CDA FAILED: transaction-data hash mismatch"
			});
			progress.MarkResults(result);
			Assert.Contains(progress.PassTexts, text => text.Contains("transaction-data hash mismatch"));
		});
	}

	private static IEnumerable<Control> All(Control root)
	{
		foreach (Control control in root.Controls)
		{
			yield return control;
			foreach (var child in All(control)) yield return child;
		}
	}
	private static void OnSta(Action body)
	{
		Exception? failure = null;
		var t = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
		t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	private static CardReadResult TwoPassResult()
	{
		var r = new CardReadResult();
		r.Stages.Add(new StageResult { Name = "Contact · Application selection", Status = StageStatus.Pass, Section = "APPLICATION SELECTION" });
		r.Stages.Add(new StageResult { Name = "Contact · Processing restrictions", Status = StageStatus.Warn, Summary = "Application version differs", Section = "PROCESSING RESTRICTIONS" });
		r.Stages.Add(new StageResult { Name = "Contactless · Dynamic data authentication (fDDA)", Status = StageStatus.Fail, Summary = "fDDA FAILED: the 9F4B signature does not open with the ICC key.", Section = "CONTACTLESS COMPLETION (GPO)" });
		var check = new PvtCheck { Id = "SCH 010", Group = "Contact · Scheme (Visa)", Description = "Required data", Status = PvtStatus.Fail };
		check.Lines.Add("✘ 9F07 missing: Visa requires it on the contact interface.");
		r.Checks.Add(check);
		return r;
	}

	[Fact]
	public void Failed_and_warning_steps_are_marked_under_their_interface_with_the_reason()
	{
		OnSta(() =>
		{
			using var p = new TransactionProgressForm("Running the transaction");
			p.Step("INSERT THE CARD IN THE CHIP READER");
			p.Step("PASS Contact"); p.Step("RESET"); p.Step("APPLICATION SELECTION"); p.Step("PROCESSING RESTRICTIONS"); p.Step("PASS RESULT FAIL");
			p.Step("TAP THE CARD ON THE CONTACTLESS READER");
			p.Step("PASS Contactless"); p.Step("RESET"); p.Step("CONTACTLESS COMPLETION (GPO)"); p.Step("PASS RESULT FAIL");
			var r = TwoPassResult();
			p.MarkResults(r);
			p.Done(CardReaderForm.ShortVerdict(r)!, StageStatus.Fail);

			var nodes = p.AllNodes.ToList();
			Assert.Contains(nodes, n => n.Text == "✔  Card presentation");                                   // not "passed"
			var fdda = nodes.Single(n => n.Text.Contains("Contactless completion (GPO)"));
			Assert.StartsWith("✖", fdda.Text);
			Assert.StartsWith("Failed: Dynamic data authentication (fDDA): fDDA FAILED", fdda.Nodes[0].Text);
			Assert.Equal("Contactless interface  — failed", fdda.Parent!.Text.Substring(3));
			var pr = nodes.Single(n => n.Text.Contains("Processing restrictions"));
			Assert.StartsWith("▲", pr.Text);
			Assert.Equal("Contact interface  — failed", pr.Parent!.Text.Substring(3));
			var checks = nodes.Single(n => n.Text.Contains("Validation checks: 1 failed"));
			Assert.Equal("Contact interface  — failed", checks.Parent!.Text.Substring(3));             // the check failed on contact
			Assert.Contains("SCH 010: 9F07 missing", checks.Nodes[0].Text);
		});
	}

	[Fact]
	public void The_footer_names_the_failures_without_their_reasons()
	{
		string v = CardReaderForm.ShortVerdict(TwoPassResult())!;
		Assert.Equal("FAILED — 2 problems: Contactless · Dynamic data authentication, Contact · SCH 010. Failed steps are marked in red above.", v);
		Assert.DoesNotContain("9F4B", v);
		Assert.Null(CardReaderForm.ShortVerdict(new CardReadResult()));
	}

	[Fact]
	public void A_failed_fDDA_is_reported_in_one_clear_sentence()
	{
		var card = new ContactlessAndOdaTests.QvsdcCard { Fdda = true, TwoCerts = true, BreakSecondKey = true };
		var t = LiveTransaction.RunOda(card, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null }, null);
		var fdda = t.Read.Stages.Single(s => s.Name == "Dynamic data authentication (fDDA)");
		Assert.Equal(StageStatus.Fail, fdda.Status);
		Assert.StartsWith("fDDA FAILED: the 9F4B signature does not open with the ICC key from the first 9F46", fdda.Summary);
		Assert.EndsWith("The card signed with a key that is not the one certified in its records.", fdda.Summary);
		Assert.DoesNotContain(". the", fdda.Summary);
		Assert.Equal("CONTACTLESS COMPLETION (GPO)", fdda.Section == "" ? "CONTACTLESS COMPLETION (GPO)" : fdda.Section.Replace("ODA PLAN", "CONTACTLESS COMPLETION (GPO)"));
	}

	[Fact]
	public void The_CPACE_AID_is_defined()
	{
		var cat = TagCatalog.Load(TagCatalog.DefaultDirectory);
		Assert.Contains("A0000008440101", cat.FindByName("CPACE")!.Aids);
		Assert.Equal("CPACE", cat.FindByAid("A0000008440101")!.Name);
	}
}

// The progress window names the reader the card is expected in, then the one
// it is read in, and the insert / tap prompt says which reader.
public class ProgressReaderTests
{
	[Fact]
	public void The_reader_is_shown_while_waiting_and_while_reading_and_is_not_a_step()
	{
		using var p = new TransactionProgressForm("Reading the card");
		p.SetReader("HID Global OMNIKEY 5422 Smartcard Reader 0", waiting: true);
		Assert.Equal("Waiting for the card on: HID Global OMNIKEY 5422 Smartcard Reader 0", p.ReaderText);
		p.Step("PASS Contact");
		p.Step("READER HID Global OMNIKEY 5422 Smartcard Reader 0");
		Assert.Equal("Reader: HID Global OMNIKEY 5422 Smartcard Reader 0", p.ReaderText);
		p.Step("READER WAIT HID Global OMNIKEY 5422CL Smartcard Reader 0");
		Assert.Equal("Waiting for the card on: HID Global OMNIKEY 5422CL Smartcard Reader 0", p.ReaderText);
		Assert.DoesNotContain(p.StepTexts, t => t.Contains("READER"));   // announcements, not steps
		Assert.Equal(1, p.PassCount);
	}
}
