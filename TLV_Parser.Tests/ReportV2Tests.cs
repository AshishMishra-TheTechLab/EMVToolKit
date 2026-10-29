using System.Text.RegularExpressions;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The second round of report and run-plan requests: user and computer in the
// header, the interface as chosen, PAN in groups of four, N/A for what was
// not used, numbered checks all detailed with suggested actions, APDUs as
// sent / received, the transaction plan and the magnetic-stripe cases.
public class ReportV2Tests
{
	private static string Xml(byte[] docx)
	{
		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docx));
		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		return reader.ReadToEnd();
	}

	[Fact]
	public void Header_names_the_user_and_computer_and_the_PAN_is_grouped_in_fours()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		string xml = Xml(TransactionReport.Build(t.Read, t, "TRANSACTION APPROVED", new ReadOptions(), new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk }));
		Assert.Contains(">User<", xml);
		Assert.Contains(System.Security.SecurityElement.Escape(Environment.UserName)!, xml);
		Assert.Contains(">Computer<", xml);
		Assert.Contains(System.Security.SecurityElement.Escape(Environment.MachineName)!, xml);
		Assert.Contains(">4761 3400 XXXX 0019<", xml);
		Assert.Contains("Contact (ISO 7816)", xml);
		Assert.DoesNotContain("4761340000000019", xml);
	}

	[Fact]
	public void Terminal_details_say_NA_for_the_PIN_and_script_that_were_not_used()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		string xml = Xml(TransactionReport.Build(t.Read, t, "TRANSACTION APPROVED", new ReadOptions(), new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk }));
		int script = xml.IndexOf(">Issuer script<", StringComparison.Ordinal), pin = xml.IndexOf(">Offline PIN<", StringComparison.Ordinal), mag = xml.IndexOf(">Magnetic stripe test cases<", StringComparison.Ordinal);
		Assert.True(script > 0 && pin > 0 && mag > 0);
		Assert.Contains(">N/A<", xml.Substring(script, 600));
		Assert.Contains(">N/A<", xml.Substring(pin, 600));
		Assert.Contains(">N/A<", xml.Substring(mag, 600));
		Assert.DoesNotContain("not entered", xml);
		Assert.DoesNotContain(">none<", xml);
	}

	[Fact]
	public void Every_check_is_numbered_in_the_table_and_detailed_with_a_suggested_action_when_it_fails()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		var bad = new PvtCheck { Id = "CVM 020", Group = "CVM", Description = "RFU items in the CVM list are unused", Status = PvtStatus.Fail };
		bad.Lines.Add("✘ Rule 8F00: RFU bit 8 of the CVM code is set.");
		t.Read.Checks.Add(bad);
		string xml = Xml(TransactionReport.Build(t.Read, t, "TRANSACTION APPROVED", new ReadOptions(), null));
		int table = xml.IndexOf("w:name=\"checks\"", StringComparison.Ordinal);
		Assert.True(table > 0);
		Assert.Contains(">#<", xml.Substring(table, 1500));
		int firstRow = xml.IndexOf("</w:tr>", table, StringComparison.Ordinal);   // after the header row
		Assert.Contains("FAILED — CONTACT (1)", xml.Substring(firstRow, 900));                           // failures open the table
		Assert.Contains(">1</w:t>", xml.Substring(firstRow, 1500));
		int detailed = t.Read.Checks.Count(c => c.Status is PvtStatus.Fail or PvtStatus.Warn);
		Assert.Equal(detailed, Regex.Matches(xml, "↑ back to the validation checks").Count);               // details only for failures and observations
		Assert.Contains(">Contact · Cryptography<", xml);                                                 // the group under the id
		Assert.Equal(detailed, Regex.Matches(xml, "w:anchor=\"check\\d+\"").Count / 2);                   // id link and details link per detailed row
		Assert.Contains(">Validation check details<", xml);
		int fix = xml.IndexOf("CVM 020 — FAIL", StringComparison.Ordinal);
		Assert.True(fix > 0);
		Assert.Contains(">Suggested action<", xml.Substring(fix, Math.Min(3000, xml.Length - fix)));
		Assert.Contains("Fix the CVM list (8E)", xml.Substring(fix, Math.Min(3000, xml.Length - fix)));
		// Space between the result text and its details link.
		Assert.Contains("    </w:t></w:r><w:hyperlink", xml);
	}

	[Fact]
	public void Stage_details_show_what_was_sent_and_received_and_a_suggested_action_for_a_failed_stage()
	{
		var t = CdaAndLogTests.RunFull("A1B2C3D4E5F60718293A4B5C6D7E8F91");   // wrong IMK: cryptogram validation fails
		string xml = Xml(TransactionReport.Build(t.Read, t, "TRANSACTION FAILED", new ReadOptions(), null));
		Assert.Contains("Sent to card: GENERATE AC", xml);
		Assert.Contains("CLA 80, INS AE (GENERATE AC), P1 ", xml);
		Assert.Contains("Received from card:", xml);
		Assert.Contains("status word 9000 (OK)", xml);
		int fail = xml.IndexOf("Cryptogram validation — FAIL", StringComparison.Ordinal);
		Assert.True(fail > 0);
		int next = xml.IndexOf("w:name=\"stage", fail, StringComparison.Ordinal);
		string entry = xml.Substring(fail, (next > 0 ? next : xml.Length) - fail);
		Assert.Contains(">Suggested action<", entry);
		Assert.Contains("IMK-AC for this BIN", entry);
		Assert.DoesNotContain(">Commands and working<", xml);
	}
}

public class InterfaceAndPlanTests
{
	private static ReadOptions Opts(RsaPublicKey ca, ReadInterface i = ReadInterface.Auto) => new() { Interface = i, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000004" && idx == "04" ? ca : null };

	[Fact]
	public void A_PCSC_contactless_ATR_marks_the_interface_when_the_reader_name_says_nothing()
	{
		// OMNIKEY 5422: "Smartcard Reader 0" is the contact slot, "Smartcard Reader 1" the contactless one; the names do not say which.
		var contact = new ContactlessAndOdaTests.PayPassCard { Name = "HID Global OMNIKEY 5422 Smartcard Reader 0", Atr = "3BFF1300FF10008031E06B0455F50227555555555555" };
		Assert.Equal("contact", EmvCardReader.Read(contact, Opts(contact.CaKey)).Interface);
		var cl = new ContactlessAndOdaTests.PayPassCard { Name = "HID Global OMNIKEY 5422 Smartcard Reader 1", Atr = "3B8E800180318066B1840C016E01830090001C" };
		Assert.Equal("contactless", EmvCardReader.Read(cl, Opts(cl.CaKey)).Interface);
		Assert.Equal("contactless", EmvCardReader.AtrHint("3B8F8001804F0CA000000306030001000000006A"));
		Assert.Equal("contact", EmvCardReader.AtrHint("3B6D00000031C071D6650005B4A1"));
	}

	[Fact]
	public void A_missing_or_malformed_name_over_contactless_is_a_warning_and_a_failure_over_contact()
	{
		var none = new ContactlessAndOdaTests.PayPassCard { NameHexOverride = "" };
		var r = EmvCardReader.Read(none, Opts(none.CaKey, ReadInterface.Contactless));
		var stage = r.Stages.Single(s => s.Name == "Cardholder data");
		Assert.Equal(StageStatus.Warn, stage.Status);
		Assert.Contains("not mandatory on this interface", stage.Summary);
		Assert.Equal(PvtStatus.NotApplicable, r.Checks.Single(c => c.Id == "R 5F20 001").Status);
		Assert.DoesNotContain(r.Stages, s => s.Status == StageStatus.Fail);

		var bad = new ContactlessAndOdaTests.PayPassCard { NameHexOverride = "54455354204341524400" };   // "TEST CARD" + 00: no separator, not ans
		var rc = EmvCardReader.Read(bad, Opts(bad.CaKey, ReadInterface.Contactless));
		Assert.Equal(StageStatus.Warn, rc.Stages.Single(s => s.Name == "Cardholder data").Status);
		Assert.Equal(PvtStatus.Warn, rc.Checks.Single(c => c.Id == "R 5F20 001").Status);
		var over = new ContactlessAndOdaTests.PayPassCard { NameHexOverride = "54455354204341524400" };
		var rk = EmvCardReader.Read(over, Opts(over.CaKey, ReadInterface.Contact));
		Assert.Equal(StageStatus.Fail, rk.Stages.Single(s => s.Name == "Cardholder data").Status);
		Assert.Equal(PvtStatus.Fail, rk.Checks.Single(c => c.Id == "R 5F20 001").Status);
	}

	[Fact]
	public void The_banner_and_the_failure_list_name_every_failed_check_with_its_reason()
	{
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		var bad = new PvtCheck { Id = "GPO 011", Group = "Contact · GPO", Description = "All RFU bits of the AIP are zero", Status = PvtStatus.Fail };
		bad.Lines.Add("✘ RFU bits set: byte 1 80, byte 2 00.");
		t.Read.Checks.Add(bad);
		using var form = new CardReaderForm();
		form.Show(t.Read, t);
		Assert.StartsWith("VALIDATION FAILED", form.VerdictText);
		Assert.DoesNotContain("TRANSACTION APPROVED", form.VerdictText);
		Assert.Contains("1 validation check FAILED: GPO 011 (RFU bits set: byte 1 80, byte 2 00.)", form.VerdictText);
		Assert.Equal(1, form.ResultsView);                       // switched to the checks, the failed one in view
		Assert.True(form.ValidationChecksVisible);
		Assert.Single(form.FailureReasons);
		Assert.Contains("GPO 011 — All RFU bits of the AIP are zero: RFU bits set", form.FailureReasons[0]);
	}

	[Fact]
	public void The_progress_window_shows_the_tap_or_insert_prompt_while_waiting()
	{
		using var p = new TransactionProgressForm("Reading the card");
		p.Step("RESET");
		Assert.False(p.PromptShowing);
		p.Step("TAP THE CARD ON THE CONTACTLESS READER");
		Assert.True(p.PromptShowing);
		p.Step("RESET");
		Assert.False(p.PromptShowing);
		p.Step("INSERT THE CARD IN THE CHIP READER");
		Assert.True(p.PromptShowing);
		p.Done("done", StageStatus.Pass);
		Assert.False(p.PromptShowing);
	}

	[Fact]
	public void A_contactless_card_with_the_PAN_only_in_track_2_reads_cleanly()
	{
		var card = new ContactlessAndOdaTests.MsdLikeCard();
		var r = EmvCardReader.Read(card, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88" });
		Assert.Equal("4761340000000019", r.Image!.PanDigits);
		Assert.True(r.Image.PanFromTrack2);
		Assert.Equal("301231", r.Image.Expiry);
		var ch = r.Stages.Single(s => s.Name == "Cardholder data");
		Assert.NotEqual(StageStatus.Fail, ch.Status);
		Assert.Contains("track 2", ch.Summary);
		Assert.NotEqual(StageStatus.Fail, r.Stages.Single(s => s.Name == "Processing restrictions").Status);
		Assert.Contains("Not applicable", r.Stages.Single(s => s.Name == "Terminal action analysis").Summary);
		Assert.DoesNotContain(r.Stages, s => s.Status == StageStatus.Fail);
		Assert.Equal(PvtStatus.Pass, r.Checks.Single(c => c.Id == "R 5A 001").Status);
		Assert.Equal(PvtStatus.Pass, r.Checks.Single(c => c.Id == "R 5F24 001").Status);
		Assert.Equal(PvtStatus.Pass, r.Checks.Single(c => c.Id == "R 57 001").Status);
		Assert.DoesNotContain(r.Checks, c => c.Status == PvtStatus.Fail);
		Assert.Equal("PASS", TransactionReport.Verdict(r));
		string xml; using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(TransactionReport.Build(r, null, "CARD READ", new ReadOptions(), null)))) using (var rd = new StreamReader(zip.GetEntry("word/document.xml")!.Open())) xml = rd.ReadToEnd();
		Assert.Contains(">4761 3400 XXXX 0019<", xml);
		Assert.Contains("12/30 (MM/YY)", xml);
	}

	[Fact]
	public void Terminal_details_name_the_country_and_currency_and_show_the_amount_in_money()
	{
		Assert.Equal("0784 (United Arab Emirates)", TransactionReport.CountryText("0784"));
		Assert.Equal("0784 (AED, UAE Dirham)", TransactionReport.CurrencyText("0784"));
		Assert.Equal("000000000100 (AED 1.00)", TransactionReport.AmountText("000000000100", "0784"));
		Assert.Equal("0999", TransactionReport.CountryText("0999"));
		var t = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		string xml; using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(TransactionReport.Build(t.Read, t, "x", new ReadOptions(), null)))) using (var rd = new StreamReader(zip.GetEntry("word/document.xml")!.Open())) xml = rd.ReadToEnd();
		Assert.Contains("0784 (United Arab Emirates)", xml);
		Assert.Contains("AED 1.00", xml);
	}

	[Fact]
	public void With_Contact_chosen_only_a_contact_reader_is_used()
	{
		var contact = new ContactlessAndOdaTests.PayPassCard { Name = "HID Global OMNIKEY 5422 Smartcard Reader 0", Atr = "3BFF1300FF10008031E06B0455F50227555555555555" };
		var cl = new ContactlessAndOdaTests.PayPassCard { Name = "ACS ACR1252 1S CL Reader PICC 0" };
		using var form = new CardReaderForm { ListOverride = () => new[] { cl.Name, contact.Name }, ConnectOverride = n => n == contact.Name ? contact : cl };
		form.RefreshReaders();
		form.SelectInterface(1);   // Contact
		var r = form.ReadCard();
		Assert.NotNull(r);
		Assert.Equal("contact", r!.Interface);
		Assert.Empty(cl.Received);
		Assert.NotEmpty(contact.Received);
	}

	[Fact]
	public void The_progress_window_is_a_tree_with_one_branch_per_interface_each_with_its_own_result()
	{
		using var p = new TransactionProgressForm("Reading the card");
		p.Step("PASS Contact"); p.Step("RESET"); p.Step("APPLICATION SELECTION"); p.Step("PASS RESULT PASS");
		p.Step("TAP THE CARD ON THE CONTACTLESS READER");
		p.Step("PASS Contactless"); p.Step("RESET"); p.Step("PASS RESULT FAIL");
		Assert.Equal(2, p.PassCount);
		Assert.Contains(p.StepTexts, t => t.EndsWith("Reset"));
		p.Done("CARD READ WITH ERRORS", StageStatus.Fail);
		var branches = p.PassTexts.ToList();
		Assert.StartsWith("✔", branches[0]); Assert.Contains("Contact interface  — passed", branches[0]);
		Assert.StartsWith("✖", branches[1]); Assert.Contains("Contactless interface  — failed", branches[1]);
		Assert.False(p.PromptShowing);
	}

	[Fact]
	public void With_Auto_the_contact_pass_always_comes_first_even_when_the_card_was_presented_contactless()
	{
		var contact = new ContactlessAndOdaTests.PayPassCard { Name = "HID Global OMNIKEY 5422 Smartcard Reader 1", Atr = "3BFF1300FF10008031E06B0455F50227555555555555" };
		var cl = new ContactlessAndOdaTests.PayPassCard { Name = "HID Global OMNIKEY 5422CL Smartcard Reader 0" };
		using var form = new CardReaderForm { ListOverride = () => new[] { cl.Name, contact.Name }, ConnectOverride = n => n == contact.Name ? contact : cl };
		form.RefreshReaders();   // the contactless reader is listed first and holds the card
		var r = form.ReadCard();
		Assert.NotNull(r);
		Assert.Equal("contact + contactless", r!.Interface);
		Assert.StartsWith("Contact · ", r.Stages[0].Name);
		Assert.Contains(r.Trace, l => l.Contains("CONTACT PASS"));
		Assert.True(r.Trace.FindIndex(l => l.Contains("CONTACT PASS")) < r.Trace.FindIndex(l => l.Contains("CONTACTLESS PASS")));
		Assert.Contains(form.StageGroups, g => g == "Contact · Card read");
		Assert.Contains(form.StageGroups, g => g == "Contactless · Card read");
	}

	[Fact]
	public void A_second_pass_that_loses_the_card_is_reported_as_a_failed_stage_and_the_first_pass_survives()
	{
		var contact = new ContactlessAndOdaTests.PayPassCard { Name = "HID Global OMNIKEY 5422 Smartcard Reader 0", Atr = "3BFF1300FF10008031E06B0455F50227555555555555" };
		var lost = new ContactlessAndOdaTests.PayPassCard { Name = "HID Global OMNIKEY 5422CL Smartcard Reader 0", Lost = true };
		using var form = new CardReaderForm { ListOverride = () => new[] { contact.Name, lost.Name }, ConnectOverride = n => n == contact.Name ? contact : lost };
		form.RefreshReaders();
		var r = form.ReadCard();
		Assert.NotNull(r);
		Assert.Contains(r!.Stages, s => s.Name == "Contact · Application selection" && s.Status == StageStatus.Pass);
		var comm = r.Stages.Single(s => s.Name == "Contactless · Card communication");
		Assert.Equal(StageStatus.Fail, comm.Status);
		Assert.Contains("0x8010002F", comm.Summary);
		Assert.Contains("stay on the reader", comm.Summary);
		Assert.True(CardReaderForm.IsCommunicationLoss(0x8010002F));
		Assert.False(CardReaderForm.IsCommunicationLoss(0x80100017));
	}

	[Fact]
	public void A_contact_approval_merged_with_a_contactless_GPO_completion_is_approved_and_the_report_agrees()
	{
		// The contactless pass has no TC (the card completes in the GPO); that must not read as "TC not verified".
		var contact = CdaAndLogTests.RunFull(CdaAndLogTestsAccess.Imk);
		var cl = new ContactlessAndOdaTests.QvsdcCard();
		var clTxn = LiveTransaction.Run(cl, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? cl.CaKey : null }, new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk, Oda = OdaChoice.None });
		Assert.True(clTxn.ArqcVerified);
		var read = InterfacePasses.Merge(contact.Read, clTxn.Read);
		var txn = InterfacePasses.Merge(contact, clTxn, read);
		Assert.False(txn.TcVerified);   // the flag alone would mislead
		using var form = new CardReaderForm();
		form.Show(read, txn);
		Assert.StartsWith("TRANSACTION APPROVED", form.VerdictText);
		Assert.Contains("TC verified", form.VerdictText);
		Assert.Contains("contactless completed in the GPO", form.VerdictText);
		Assert.Equal("PASS", TransactionReport.Verdict(read));
		Assert.DoesNotContain(read.Stages, s => s.Status == StageStatus.Fail);
	}

	[Fact]
	public void The_banner_fails_only_when_a_stage_fails_and_names_it()
	{
		var wrong = CdaAndLogTests.RunFull("A1B2C3D4E5F60718293A4B5C6D7E8F91");
		using var form = new CardReaderForm();
		form.Show(wrong.Read, wrong);
		Assert.StartsWith("TRANSACTION FAILED — Cryptogram validation:", form.VerdictText);
		Assert.Equal("FAIL", TransactionReport.Verdict(wrong.Read));
	}

	[Fact]
	public void A_retried_tap_stays_in_the_same_branch_with_one_result()
	{
		using var p = new TransactionProgressForm("Running the transaction");
		p.Step("PASS Contact"); p.Step("RESET"); p.Step("PASS RESULT PASS");
		p.Step("TAP THE CARD ON THE CONTACTLESS READER");
		p.Step("PASS Contactless"); p.Step("RESET"); p.Step("APPLICATION SELECTION");
		p.Step("PASS RETRY");
		p.Step("TAP THE CARD ON THE CONTACTLESS READER AGAIN AND HOLD IT STILL UNTIL THE STEPS FINISH");
		p.Step("RESET"); p.Step("APPLICATION SELECTION"); p.Step("GET PROCESSING OPTIONS");
		p.Step("PASS RESULT WARN");
		Assert.Equal(2, p.PassCount);                                       // one branch per interface, even with the retry
		var branches = p.PassTexts.ToList();
		Assert.Contains("Contactless interface  — passed with warnings", branches[1]);
		Assert.DoesNotContain(branches, b => b.Contains("failed"));
		Assert.Contains(p.StepTexts, t => t.Contains("card left the field"));
	}

	[Fact]
	public void fDDA_is_not_performed_when_the_contactless_AIP_does_not_offer_DDA()
	{
		var card = new ContactlessAndOdaTests.QvsdcCard("0020") { Fdda = true };   // byte 1 = 00: no DDA; the card still answers 9F4B when asked
		var t = LiveTransaction.Run(card, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null }, new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk, Oda = OdaChoice.Auto });
		Assert.DoesNotContain(t.Read.Stages, s => s.Name.StartsWith("Dynamic data authentication"));   // no fDDA in a transaction
		Assert.True(t.ArqcVerified);
		Assert.DoesNotContain(t.Read.Stages, s => s.Status == StageStatus.Fail);
		var oda = LiveTransaction.RunOda(new ContactlessAndOdaTests.QvsdcCard("0020") { Fdda = true }, new ReadOptions { Interface = ReadInterface.Contactless, Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000003" && idx == "04" ? card.CaKey : null }, null);
		Assert.Equal(StageStatus.Info, oda.Read.Stages.Single(s => s.Name == "Dynamic data authentication (fDDA)").Status);
	}

	[Fact]
	public void Tracks_are_accepted_with_or_without_sentinels_and_LRC()
	{
		var plain = PvtChecks.ParseTracks(new MagstripeInput { Track1 = "B4761340000000019^TEST/CARD^30122010000000000", Track2 = "4761340000000019=30122010000000000" });
		Assert.True(plain.Format1Ok && plain.Format2Ok);
		Assert.Equal("4761340000000019", plain.Pan2);
		var framed = PvtChecks.ParseTracks(new MagstripeInput { Track1 = "%B4761340000000019^TEST/CARD^30122010000000000?;", Track2 = ";4761340000000019=30122010000000000?\u0005 " });
		Assert.True(framed.Format1Ok && framed.Format2Ok);
		Assert.Equal("3012", framed.Exp2);
		Assert.Equal("201", framed.Sc2);
		Assert.Equal("0000000000", framed.Dd2);
	}

	[Fact]
	public void The_progress_tree_shows_the_commands_under_each_step()
	{
		using var p = new TransactionProgressForm("Reading the card");
		p.Step("PASS Contact"); p.Step("APPLICATION SELECTION");
		p.Line("> SELECT 2PAY.SYS.DDF01"); p.Line("  00A404000E325041592E5359532E444446303100"); p.Line("< 6F1A840E... 9000"); p.Line(""); p.Line("──── GPO ────");
		Assert.Equal(3, p.LineCount);
		Assert.Contains(p.StepTexts, t => t.EndsWith("Application selection"));
	}

	[Fact]
	public void Stage_groups_follow_the_phase_of_the_transaction()
	{
		Assert.Equal("Card read", CardReaderForm.StageGroup("GPO and records"));
		Assert.Equal("Offline data authentication", CardReaderForm.StageGroup("Combined DDA/AC (CDA)"));
		Assert.Equal("Terminal decisions", CardReaderForm.StageGroup("Cardholder verification"));
		Assert.Equal("Transaction with the issuer", CardReaderForm.StageGroup("First GENERATE AC with CDA"));
		Assert.Equal("Contactless · Transaction with the issuer", CardReaderForm.StageGroup("Contactless · Cryptogram validation"));
	}

	[Fact]
	public void A_contact_reader_answering_the_PPSE_is_still_reported_as_contact()
	{
		var card = new ContactlessAndOdaTests.PayPassCard { Name = "Broadcom Corp Contacted SmartCard 0" };
		var r = EmvCardReader.Read(card, Opts(card.CaKey));
		Assert.Equal("contact", r.Interface);
		Assert.StartsWith("00A40400" + "0E" + "315041592E5359532E4444463031", card.Received[0]);   // PSE tried first on a contact reader
	}

	[Fact]
	public void The_chosen_interface_wins_over_the_directory_that_answered()
	{
		var card = new ContactlessAndOdaTests.PayPassCard { Name = "Generic Dual Interface Reader 0" };
		Assert.Equal("contactless", EmvCardReader.Read(card, Opts(card.CaKey, ReadInterface.Contactless)).Interface);
		var again = new ContactlessAndOdaTests.PayPassCard { Name = "Generic Dual Interface Reader 0" };
		Assert.Equal("contact", EmvCardReader.Read(again, Opts(again.CaKey, ReadInterface.Contact)).Interface);
		var auto = new ContactlessAndOdaTests.PayPassCard { Name = "ACS ACR1252 1S CL Reader PICC 0" };
		Assert.Equal("contactless", EmvCardReader.Read(auto, Opts(auto.CaKey)).Interface);
	}

	[Fact]
	public void The_plan_can_stop_after_the_first_GENERATE_AC()
	{
		var card = new ContactlessAndOdaTests.PayPassCard();
		var t = LiveTransaction.Run(card, Opts(card.CaKey), new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk, SecondGenerateAc = false });
		Assert.True(t.ArqcVerified);
		Assert.Single(card.Received, a => a.StartsWith("80AE"));
		Assert.Equal(StageStatus.NotRun, t.Read.Stages.Single(s => s.Name == "Issuer authentication").Status);
		Assert.Contains("transaction plan", t.Read.Stages.Single(s => s.Name == "Second GENERATE AC").Summary);
	}

	[Fact]
	public void The_plan_can_leave_issuer_authentication_out_and_still_send_the_second_GENERATE_AC()
	{
		var card = new ContactlessAndOdaTests.PayPassCard();
		var t = LiveTransaction.Run(card, Opts(card.CaKey), new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk, IssuerAuthentication = false });
		Assert.Equal(2, card.Received.Count(a => a.StartsWith("80AE")));
		Assert.Equal(StageStatus.NotRun, t.Read.Stages.Single(s => s.Name == "Issuer authentication").Status);
		Assert.Contains("no ARPC sent", t.Read.Stages.Single(s => s.Name == "Issuer authentication").Summary);
	}

	[Fact]
	public void Stages_left_out_of_the_plan_do_not_appear_in_the_report()
	{
		var card = new ContactlessAndOdaTests.PayPassCard();
		var t = LiveTransaction.Run(card, Opts(card.CaKey), new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk, SecondGenerateAc = false });
		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(TransactionReport.Build(t.Read, t, "x", new ReadOptions(), null)));
		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		string xml = reader.ReadToEnd();
		Assert.DoesNotContain("Not requested in the transaction plan", xml);
		Assert.DoesNotContain(">Second GENERATE AC<", xml);
		Assert.Contains(">First GENERATE AC with CDA<", xml);
	}

	[Fact]
	public void With_Auto_and_two_readers_the_card_is_run_on_both_interfaces_and_the_results_are_merged()
	{
		var contact = new ContactlessAndOdaTests.PayPassCard { Name = "HID Global OMNIKEY 5422 Smartcard Reader 0", Atr = "3BFF1300FF10008031E06B0455F50227555555555555" };
		var cl = new ContactlessAndOdaTests.PayPassCard { Name = "HID Global OMNIKEY 5422 Smartcard Reader 1" };
		using var form = new CardReaderForm { ListOverride = () => new[] { contact.Name, cl.Name }, ConnectOverride = n => n == contact.Name ? contact : cl };
		form.RefreshReaders();
		Assert.Equal("", form.InterfaceLock);          // names say nothing: Auto stays available
		Assert.Equal(0, form.InterfaceIndex);
		var r = form.ReadCard();
		Assert.NotNull(r);
		Assert.Equal("contact + contactless", r!.Interface);
		Assert.Contains(r.Stages, s => s.Name == "Contact · Application selection");
		Assert.Contains(r.Stages, s => s.Name == "Contactless · Application selection");
		Assert.Contains(r.Checks, c => c.Group == "Contact · GPO");
		Assert.Contains(r.Checks, c => c.Group == "Contactless · GPO");
		Assert.NotEmpty(contact.Received); Assert.NotEmpty(cl.Received);
		Assert.Contains(r.Trace, l => l.Contains("CONTACTLESS PASS"));
	}

	[Fact]
	public void A_contact_only_reader_locks_the_interface_to_Contact()
	{
		var card = new ContactlessAndOdaTests.PayPassCard { Name = "Broadcom Corp Contacted SmartCard 0" };
		using var form = new CardReaderForm { ListOverride = () => new[] { card.Name }, ConnectOverride = _ => card };
		form.RefreshReaders();
		Assert.Equal("contact", form.InterfaceLock);
		Assert.Equal(1, form.InterfaceIndex);
		var r = form.ReadCard();
		Assert.Equal("contact", r!.Interface);
		using var cl = new CardReaderForm { ListOverride = () => new[] { "ACS ACR1252 1S CL Reader PICC 0" }, ConnectOverride = _ => card };
		cl.RefreshReaders();
		Assert.Equal("contactless", cl.InterfaceLock);
		Assert.Equal(2, cl.InterfaceIndex);
	}

	[Fact]
	public void The_plan_without_the_first_GENERATE_AC_runs_offline_data_authentication_only()
	{
		var card = new ContactlessAndOdaTests.PayPassCard();
		string dir = Path.Combine(Path.GetTempPath(), "tlv_plan_" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		var store = CaKeyStore.Load(Path.Combine(AppContext.BaseDirectory, "ca-keys.json"), Path.Combine(dir, "user.json"));
		store.Add("Mastercard", "A000000004", "04", card.CaMod, "03", "test");
		using var form = new CardReaderForm { ListOverride = () => new[] { "Scripted reader" }, ConnectOverride = _ => card, KeyStore = store, PlanOverride = new TransactionPlan { Transaction = false } };
		form.RefreshReaders();
		var t = form.RunTransaction();
		Assert.NotNull(t);
		Assert.True(t!.OdaOnly);
		Assert.StartsWith("ODA PASSED", form.VerdictText);
		Assert.DoesNotContain(t.Read.Checks, c => c.Id == "Check AC Key");
		Assert.DoesNotContain(t.Read.Stages, s => s.Name == "Cryptogram validation");
	}

	[Fact]
	public void The_card_reader_tab_applies_the_plan_override_in_place_of_the_dialog()
	{
		var card = new ContactlessAndOdaTests.PayPassCard();
		using var form = new CardReaderForm { ListOverride = () => new[] { "Scripted reader" }, ConnectOverride = _ => card, PlanOverride = new TransactionPlan { SecondGenerateAc = false } };
		form.RefreshReaders();
		form.SetIssuerKeys(CdaAndLogTestsAccess.Imk, CdaAndLogTestsAccess.Imk, CdaAndLogTestsAccess.Imk);
		var t = form.RunTransaction();
		Assert.NotNull(t);
		Assert.Single(card.Received, a => a.StartsWith("80AE"));
		Assert.Equal(StageStatus.NotRun, t!.Read.Stages.Single(s => s.Name == "Second GENERATE AC").Status);
	}

	[Fact]
	public void The_plan_form_collects_the_stripe_data_and_applies_it()
	{
		var keys = new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk, OfflinePin = "1234", Script = ScriptChoice.PinUnblock };
		using var dlg = new TransactionPlanForm("Scripted reader", keys, "Auto", "PIN unblock", new PlanFacts { OfflinePinRequired = true, PinTryCounter = 3 });
		Assert.True(dlg.PinAsked);
		Assert.True(dlg.ScriptOffered);   // chosen on the tab
		dlg.Set(new TransactionPlan { OfflinePin = false, Script = false, Magstripe = true, Track1 = "%B5413330000000019^TEST/CARD^30102019879250?", Track2 = ";5413330000000019=30102019879250?", Track1Offset = 2, Track2Offset = 1 });
		Assert.True(dlg.Collect());
		dlg.Plan.ApplyTo(keys);
		Assert.Equal("", keys.OfflinePin);
		Assert.Equal(ScriptChoice.None, keys.Script);
		Assert.NotNull(keys.Magstripe);
		Assert.Equal(2, keys.Magstripe!.Track1Offset);
		Assert.Equal(1, keys.Magstripe.Track2Offset);
		Assert.StartsWith(";5413", keys.Magstripe.Track2);
	}

	[Fact]
	public void The_selection_box_asks_for_a_PIN_only_when_the_CVM_list_wants_one_and_offers_a_script_only_when_the_card_needs_it()
	{
		var keys = new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk };
		using var plain = new TransactionPlanForm("Scripted reader", keys, "Auto", "No script", new PlanFacts { OfflinePinRequired = false });
		Assert.False(plain.PinAsked);
		Assert.False(plain.ScriptOffered);

		var facts = new PlanFacts { OfflinePinRequired = true, PinTryCounter = 0, NeededScript = ScriptChoice.PinUnblock, ScriptReason = "the PIN try counter is 0: PIN UNBLOCK" };
		using var needy = new TransactionPlanForm("Scripted reader", keys, "Auto", "No script", facts);
		Assert.True(needy.PinAsked);
		Assert.True(needy.ScriptOffered);
		needy.Set(new TransactionPlan { OfflinePin = true, Pin = "1234", Script = true });
		Assert.True(needy.Collect());
		needy.Plan.ApplyTo(keys);
		Assert.Equal("1234", keys.OfflinePin);
		Assert.Equal(ScriptChoice.PinUnblock, keys.Script);   // the card's state chose it
	}

	[Fact]
	public void Plan_facts_come_from_the_CVM_list_and_the_PIN_try_counter()
	{
		var online = new ContactlessAndOdaTests.PayPassCard();
		var r1 = EmvCardReader.Read(online, new ReadOptions { Un = "264A4E88" });
		var f1 = PlanFacts.From(r1);
		Assert.False(f1.OfflinePinRequired);                   // 42 = online PIN, 1E signature, 1F no CVM
		Assert.Contains("online PIN", f1.CvmText);
		Assert.Null(f1.NeededScript);

		var offline = new ContactlessAndOdaTests.PayPassCard("4103" + "4403" + "1F00");   // plaintext PIN, enciphered PIN, no CVM
		var r2 = EmvCardReader.Read(offline, new ReadOptions { Un = "264A4E88" });
		Assert.True(PlanFacts.From(r2).OfflinePinRequired);
		Assert.Contains("plaintext PIN", PlanFacts.From(r2).CvmText);
	}
}

public class MagstripeCheckTests
{
	private static ReadOptions Opts(RsaPublicKey ca) => new() { Un = "264A4E88", CaLookup = (rid, idx) => rid == "A000000004" && idx == "04" ? ca : null };
	private static LiveTransactionResult Run(ContactlessAndOdaTests.PayPassCard card, MagstripeInput m) =>
		LiveTransaction.Run(card, Opts(card.CaKey), new LiveTransactionOptions { ImkAc = CdaAndLogTestsAccess.Imk, SecondGenerateAc = false, Magstripe = m });
	private static PvtCheck Check(LiveTransactionResult t, string id) => t.Read.Checks.Single(c => c.Id == id);

	[Fact]
	public void A_stripe_that_matches_the_chip_passes_every_magstripe_case()
	{
		// Chip track 2: 5413330000000019 D 3010 201 1519250 F → stripe CVV field at offset 1 is 987, chip iCVV field 151.
		var card = new ContactlessAndOdaTests.PayPassCard();
		var t = Run(card, new MagstripeInput { Track1 = "%B5413330000000019^TEST/CARD^30102019879250?", Track2 = ";5413330000000019=30102019879250?", Track1Offset = 0, Track2Offset = 0 });
		foreach (var id in new[] { "MagStripe 010", "MagStripe 020", "MagStripe 030", "MagStripe 035", "MagStripe 040", "MagStripe 045", "MagStripe 050", "MagStripe 110", "MagStripe 120", "MagStripe 140", "MagStripe 145", "MagStripe 150", "MagStripe 155", "MagStripe 200", "MagStripe 310", "R MagStripe 1", "R MagStripe 2", "R MagStripe 3", "R MagStripe 4", "R MagStripe 5" })
			Assert.True(Check(t, id).Status == PvtStatus.Pass, id + ": " + Check(t, id).Summary);
		Assert.Contains(Check(t, "R MagStripe 5").Lines, l => l.Contains("Stripe CVV at offset 0: 987; chip field at offset 0: 151"));
		Assert.Equal(PvtStatus.NotApplicable, Check(t, "R MagStripe 6").Status);   // this card carries no 9F1F

		var with1F = new ContactlessAndOdaTests.PayPassCard(track1Dd: "1519250");   // chip track 1 data holds the iCVV field 151
		var t1 = Run(with1F, new MagstripeInput { Track1 = "%B5413330000000019^TEST/CARD^30102019879250?", Track2 = ";5413330000000019=30102019879250?", Track1Offset = 0, Track2Offset = 0 });
		Assert.Equal(PvtStatus.Pass, Check(t1, "R MagStripe 6").Status);
		var clone = new ContactlessAndOdaTests.PayPassCard(track1Dd: "9879250");
		var t2 = Run(clone, new MagstripeInput { Track1 = "%B5413330000000019^TEST/CARD^30102019879250?", Track2 = ";5413330000000019=30102019879250?", Track1Offset = 0, Track2Offset = 0 });
		Assert.Equal(PvtStatus.Fail, Check(t2, "R MagStripe 6").Status);
	}

	[Fact]
	public void A_chip_carrying_the_stripe_CVV_instead_of_an_iCVV_fails_and_a_different_PAN_fails()
	{
		var card = new ContactlessAndOdaTests.PayPassCard();
		var t = Run(card, new MagstripeInput { Track2 = ";5413330000000019=30102011519250?", Track2Offset = 0 });   // same field as the chip
		Assert.Equal(PvtStatus.Fail, Check(t, "R MagStripe 5").Status);
		Assert.Contains("iCVV is missing", Check(t, "R MagStripe 5").Summary);
		Assert.Equal(PvtStatus.NotApplicable, Check(t, "MagStripe 020").Status);   // no track 1 typed
		Assert.Contains("Re-encode the magnetic stripe", PvtChecks.Suggestion(new PvtCheck { Id = "MagStripe 010" }));

		var other = new ContactlessAndOdaTests.PayPassCard();
		var t2 = Run(other, new MagstripeInput { Track2 = ";5413330000000027=30102019879250?", Track2Offset = 0 });
		Assert.Equal(PvtStatus.Fail, Check(t2, "R MagStripe 1").Status);
		Assert.Equal(PvtStatus.Pass, Check(t2, "MagStripe 050").Status);          // 5413330000000027 is Luhn-valid
		Assert.Equal("FAIL", TransactionReport.Verdict(t2.Read));
	}

	[Fact]
	public void Without_stripe_data_the_magstripe_cases_are_left_out_and_the_groups_name_the_interface()
	{
		var card = new ContactlessAndOdaTests.PayPassCard();
		var t = Run(card, new MagstripeInput());
		Assert.DoesNotContain(t.Read.Checks, c => c.Group.StartsWith("Magstripe"));
		Assert.DoesNotContain(t.Read.Checks, c => c.Id is "PIN" or "Check MAC Key" or "Check ENC Key" or "TEMPLATE CHK" or "CompareChipEmb");
		Assert.All(t.Read.Checks, c => Assert.StartsWith("Contactless · ", c.Group));
		var with = Run(new ContactlessAndOdaTests.PayPassCard(), new MagstripeInput { Track2 = ";5413330000000019=30102019879250?", Track2Offset = 0 });
		Assert.Contains(with.Read.Checks, c => c.Group == "Magstripe · tracks");
		Assert.Contains(with.Read.Checks, c => c.Group == "Magstripe · against chip");
	}
}

// The results and checks tables list failures first (contact, then
// contactless), then warnings, then passes, and the details follow that order.
public class ReportOrderTests
{
	[Fact]
	public void Failures_come_first_contact_before_contactless_then_warnings_then_passes()
	{
		var r = new CardReadResult { Interface = "contact" };
		void S(string name, StageStatus st) => r.Stages.Add(new StageResult { Name = name, Status = st, Summary = name + " summary" });
		S("Contact · Reset and ATR", StageStatus.Info);
		S("Contact · Application selection", StageStatus.Pass);
		S("Contactless · GPO and records", StageStatus.Fail);
		S("Contact · Processing restrictions", StageStatus.Warn);
		S("Contact · Cryptogram validation", StageStatus.Fail);
		r.Checks.Add(new PvtCheck { Id = "OK 001", Group = "Contact · Rules", Status = PvtStatus.Pass });
		r.Checks.Add(new PvtCheck { Id = "BAD 002", Group = "Contactless · Rules", Status = PvtStatus.Fail });
		r.Checks.Add(new PvtCheck { Id = "BAD 001", Group = "Contact · Rules", Status = PvtStatus.Fail });
		r.Checks.Add(new PvtCheck { Id = "OBS 001", Group = "Contact · Rules", Status = PvtStatus.Warn });

		string xml = TransactionReport.BuildDocumentXml(r, null, "x", new ReadOptions(), null);
		int Pos(string s) { int p = xml.IndexOf(s, StringComparison.Ordinal); Assert.True(p > 0, s); return p; }
		Assert.True(Pos("FAILED — CONTACT (1)") < Pos("Contact · Cryptogram validation")
			&& Pos("Contact · Cryptogram validation") < Pos("FAILED — CONTACTLESS (1)")
			&& Pos("FAILED — CONTACTLESS (1)") < Pos("Contactless · GPO and records")
			&& Pos("Contactless · GPO and records") < Pos("WARNINGS (1)")
			&& Pos("WARNINGS (1)") < Pos("PASSED (1)")
			&& Pos("PASSED (1)") < Pos("INFORMATIONAL AND NOT RUN (1)"));
		Assert.True(Pos(">BAD 001<") < Pos(">BAD 002<") && Pos(">BAD 002<") < Pos("OBSERVATIONS (1)") && Pos("OBSERVATIONS (1)") < Pos(">OK 001<"));
		Assert.True(Pos("1. Contact · Cryptogram validation — FAIL") < Pos("2. Contactless · GPO and records — FAIL"));   // details in the same order
		Assert.DoesNotContain("OK 001 — PASS", xml);                                                                     // passes have no detail entry
	}
}

// Ticked tests run after the transaction on the same card: the validation
// checks stay, the report names what ran and lists each test case.
public class TransactionWithTestsTests
{
	[Fact]
	public void Ticked_tests_run_with_the_transaction_and_the_report_lists_every_test_case()
	{
		var card = new ContactlessAndOdaTests.PayPassCard();
		using var form = new CardReaderForm { ListOverride = () => new[] { "Scripted reader" }, ConnectOverride = _ => card, PlanOverride = new TransactionPlan { OfflineTests = new() { "SDA", "DDA" } } };
		form.RefreshReaders();
		form.SetIssuerKeys(CdaAndLogTestsAccess.Imk, CdaAndLogTestsAccess.Imk, CdaAndLogTestsAccess.Imk);
		var t = form.RunTransaction();
		Assert.NotNull(t);                                                    // the transaction ran
		Assert.Contains(card.Received, a => a.StartsWith("80AE"));
		var r = t!.Read;
		Assert.NotEmpty(r.Checks);                                            // validation checks kept
		Assert.Equal(new[] { "SDA", "DDA" }, r.OfflineTests.Select(x => x.Id));
		foreach (var test in r.OfflineTests.Where(x => x.Status == StageStatus.NotRun))   // a test that does not apply keeps only its verdict
			Assert.Equal(new[] { $"{test.Name} · Test verdict" }, r.Stages.Where(s => s.Name.StartsWith(test.Name + " · ")).Select(s => s.Name));

		string xml = TransactionReport.BuildDocumentXml(r, t, "x", new ReadOptions(), null);
		Assert.Contains(">EMV transaction + offline cryptography tests<", xml);
		Assert.Contains(">Test cases performed<", xml);
		Assert.Contains(">EMV transaction<", xml);
		Assert.Contains($">Validation checks ({r.Checks.Count})<", xml);
		Assert.Contains(">SDA test<", xml);
		Assert.Contains(">DDA test<", xml);
		Assert.Contains("INFO — the step ran and its values are recorded", xml);
		Assert.True(xml.IndexOf(">Test cases performed<", StringComparison.Ordinal) > xml.IndexOf(">Terminal Details<", StringComparison.Ordinal));
	}

	[Fact]
	public void The_report_kind_names_what_ran()
	{
		Assert.Equal("Card read", TransactionReport.ReportKind(new CardReadResult(), null));
		var r = new CardReadResult();
		r.OfflineTests.Add(new OfflineTestResult { Id = "DDA" });
		Assert.Equal("Offline cryptography tests", TransactionReport.ReportKind(r, null));
		r.OfflineTests.Add(new OfflineTestResult { Id = "CVV-CHIP" });
		Assert.Equal("EMV transaction + offline cryptography tests + CVV / CVC tests", TransactionReport.ReportKind(r, new LiveTransactionResult { Read = r }));
		Assert.Contains("offline tests only", CardReaderForm.ChecksSummary(r));
	}
}
