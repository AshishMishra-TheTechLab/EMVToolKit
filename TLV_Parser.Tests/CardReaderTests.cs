using System.Text;
using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The reader logic against a scripted card: no PC/SC, no hardware. The card
// is synthetic (test BIN 476134, Luhn-valid PAN).
public class CardReaderTests
{
	private const string Pan = "4761340000000019";
	private const string Aid = "A0000000031010";

	private static string T(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;

	// A card that answers a fixed set of APDUs; anything else gets 6A82.
	internal sealed class ScriptedCard : ICardTransport
	{
		public readonly Dictionary<string, string> Script = new(StringComparer.OrdinalIgnoreCase);
		public readonly List<string> Received = new();
		public string Name => "Scripted reader";
		public string Atr => "3B8F8001804F0CA000000306030001000000006A";
		public Func<string, string?>? Dynamic;

		public byte[] Transmit(byte[] apdu)
		{
			string hex = HexUtil.Hex(apdu);
			Received.Add(hex);
			if (Script.TryGetValue(hex, out var resp)) return HexUtil.Bytes(resp);
			if (Dynamic?.Invoke(hex) is { } d) return HexUtil.Bytes(d);
			return HexUtil.Bytes("6A82");
		}
		public void Dispose() { }
	}

	private static string SelectApdu(string nameHex) => "00A40400" + (nameHex.Length / 2).ToString("X2") + nameHex + "00";
	private static string NameHex(string s) => HexUtil.Hex(Encoding.ASCII.GetBytes(s));

	private static readonly string Rec0101 = T("70", T("5A", Pan) + T("5F24", "301231") + T("5F34", "01") + T("9F4A", "82"));
	private static readonly string Rec0201 = T("70", T("8C", "9F02069F03069F1A0295055F2A029A039C019F3704") + T("8D", "8A029F3704"));

	internal static ScriptedCard VisaContactless()
	{
		var c = new ScriptedCard();
		// PPSE lists one AID
		string ppseFci = T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", T("61", T("4F", Aid) + T("50", "5649534120444542495420")))));
		c.Script[SelectApdu(NameHex(EmvCardReader.PpseName))] = ppseFci + "9000";
		// SELECT AID → FCI with a PDOL asking TTQ, amount, UN
		string fci = T("6F", T("84", Aid) + T("A5", T("50", "5649534120444542495420") + T("9F38", "9F66049F02069F3704")));
		c.Script[SelectApdu(Aid)] = fci + "9000";
		// GPO: format 2 with AIP + AFL (SFI 1 rec 1, SFI 2 rec 1)
		c.Dynamic = apdu =>
		{
			if (apdu.StartsWith("80A80000")) return T("77", T("82", "2000") + T("94", "0801010110010100")) + "9000";
			if (apdu == "00B2010C00") return Rec0101 + "9000";
			if (apdu == "00B2011400") return Rec0201 + "9000";
			if (apdu == "80CA9F3600") return T("9F36", "0007") + "9000";
			if (apdu == "80CA9F1700") return T("9F17", "03") + "9000";
			return null;
		};
		return c;
	}

	[Fact]
	public void Reads_a_contactless_card_through_PPSE_GPO_and_the_AFL_records()
	{
		var card = VisaContactless();
		var r = EmvCardReader.Read(card, new ReadOptions { Un = "11223344" });

		Assert.Equal("contactless", r.Interface);
		Assert.Equal(Aid, r.Aid);
		Assert.Equal("VISA DEBIT", r.Label);
		Assert.Equal("2000", r.Aip);
		Assert.Equal("0801010110010100", r.Afl);
		Assert.Equal(2, r.Records.Count);
		Assert.Equal("0007", r.Data["9F36"]);
		Assert.Equal("03", r.Data["9F17"]);
		Assert.Empty(r.Warnings);

		// The PDOL was filled: TTQ (4) + amount (6) + UN (4) = 14 bytes behind an 83 template
		string gpo = card.Received.Single(a => a.StartsWith("80A80000"));
		Assert.Equal("80A80000" + "10" + "830E" + "B6004000" + "000000000100" + "11223344" + "00", gpo);   // no ODA bit on a plain read
	}

	[Fact]
	public void Multiple_applications_are_presented_with_AID_and_name_before_SELECT_AID()
	{
		const string secondAid = "A0000000041010";
		var card = new ScriptedCard();
		string first = T("61", T("4F", Aid) + T("50", NameHex("Visa Debit")));
		string second = T("61", T("4F", secondAid) + T("50", NameHex("Mastercard")) + T("9F12", NameHex("Mastercard Credit")));
		string ppseFci = T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", first + second)));
		card.Script[SelectApdu(NameHex(EmvCardReader.PpseName))] = ppseFci + "9000";
		card.Script[SelectApdu(secondAid)] = T("6F", T("84", secondAid) + T("A5", T("50", NameHex("Mastercard Credit")))) + "9000";
		card.Dynamic = apdu => apdu.StartsWith("80A8") ? T("80", "0000") + "9000" : null;

		IReadOnlyList<CardApplication>? offered = null;
		var result = EmvCardReader.Read(card, new ReadOptions
		{
			GetData = false,
			ReadLog = false,
			SelectApplication = applications => { offered = applications; return secondAid; }
		});

		Assert.NotNull(offered);
		Assert.Equal(new[] { Aid, secondAid }, offered!.Select(a => a.Aid));
		Assert.Equal(new[] { "Visa Debit", "Mastercard Credit" }, offered.Select(a => a.Name));
		Assert.Equal(secondAid, result.Aid);
		Assert.Contains(SelectApdu(secondAid), card.Received);
		Assert.DoesNotContain(SelectApdu(Aid), card.Received);

		// One 61 entry per application is the directory's normal shape, not a repeated tag.
		var once = result.Checks.Single(c => c.Id == "PSE FCI 015");
		Assert.Equal(PvtStatus.Pass, once.Status);
	}

	[Fact]
	public void Cancelling_multiple_application_selection_stops_before_SELECT_AID()
	{
		const string secondAid = "A0000000041010";
		var card = new ScriptedCard();
		string entries = T("61", T("4F", Aid) + T("50", NameHex("Visa"))) +
			T("61", T("4F", secondAid) + T("50", NameHex("Mastercard")));
		card.Script[SelectApdu(NameHex(EmvCardReader.PpseName))] = T("6F", T("A5", T("BF0C", entries))) + "9000";

		var ex = Assert.Throws<CardReadException>(() => EmvCardReader.Read(card, new ReadOptions
		{
			SelectApplication = _ => null
		}));

		Assert.Contains("cancelled", ex.Message, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain(SelectApdu(Aid), card.Received);
		Assert.DoesNotContain(SelectApdu(secondAid), card.Received);
	}

	[Fact]
	public void The_read_image_parses_and_builds_a_card_image_like_perso_data()
	{
		var r = EmvCardReader.Read(VisaContactless(), new ReadOptions { Un = "11223344" });

		Assert.StartsWith("XEMV9102", r.Perso);
		Assert.Contains("~9104", r.Perso);
		Assert.Contains("~0101", r.Perso);
		Assert.Contains("~0201", r.Perso);

		Assert.NotNull(r.Image);
		Assert.Equal(Pan, r.Image!.PanDigits);
		Assert.Equal("2000", r.Image.Aip);
		Assert.Equal("0801010110010100", r.Image.Afl);
		Assert.Equal("Visa", r.Image.SchemeName);
		Assert.Equal(Rec0101.Substring(4), r.Image.Records[(1, 1)].ContentHex);   // the 70 wrapper stripped
	}

	[Fact]
	public void Falls_back_to_PSE_then_RID_selection_and_handles_a_format_1_GPO()
	{
		var c = new ScriptedCard();
		// No PPSE, no PSE: only a partial SELECT by RID answers
		c.Script[SelectApdu("A000000003")] = T("6F", T("84", Aid) + T("A5", T("50", "56495341"))) + "9000";
		c.Script[SelectApdu(Aid)] = T("6F", T("84", Aid) + T("A5", T("50", "56495341"))) + "9000";
		c.Dynamic = apdu =>
		{
			if (apdu == "80A8000002830000") return T("80", "3900" + "08010100") + "9000";   // format 1: AIP + AFL
			if (apdu == "00B2010C00") return Rec0101 + "9000";
			return null;
		};

		var r = EmvCardReader.Read(c, new ReadOptions { Interface = ReadInterface.Contact, GetData = false });

		Assert.Contains(c.Received, a => a == SelectApdu(NameHex(EmvCardReader.PseName)));
		Assert.Contains(r.Warnings, w => w.Contains("AIDs and RIDs of every scheme"));
		Assert.Equal("contact", r.Interface);
		Assert.Equal("3900", r.Aip);
		Assert.Equal("08010100", r.Afl);
		Assert.Single(r.Records);
		Assert.Contains("9104" + "0A" + "82023900" + "940408010100", r.Perso);
	}

	[Fact]
	public void GET_RESPONSE_and_wrong_Le_are_handled_for_T0_cards()
	{
		var c = new ScriptedCard();
		string fci = T("6F", T("84", Aid) + T("A5", T("50", "56495341")));
		c.Script[SelectApdu(NameHex(EmvCardReader.PpseName))] = "6C" + (fci.Length / 2).ToString("X2");           // wrong Le: resend
		c.Script["00A40400" + "0E" + NameHex(EmvCardReader.PpseName) + (fci.Length / 2).ToString("X2")] = fci + "9000";
		c.Script[SelectApdu(Aid)] = "6110";                                                                       // data waiting: GET RESPONSE
		c.Script["00C0000010"] = fci + "9000";
		c.Dynamic = apdu => apdu.StartsWith("80A8") ? T("80", "0000") + "9000" : null;

		var r = new CardReadResult();
		var (resp, sw) = EmvCardReader.Send(c, r, "SELECT PPSE", SelectApdu(NameHex(EmvCardReader.PpseName)));
		Assert.Equal("9000", sw);
		Assert.Equal(fci, resp);
		(resp, sw) = EmvCardReader.Send(c, r, "SELECT AID", SelectApdu(Aid));
		Assert.Equal("9000", sw);
		Assert.Equal(fci, resp);
	}

	[Fact]
	public void A_card_with_no_selectable_application_reports_it_with_the_trace_kept()
	{
		var c = new ScriptedCard();   // answers 6A82 to everything
		var ex = Assert.Throws<CardReadException>(() => EmvCardReader.Read(c, new ReadOptions()));
		Assert.Contains("no payment application", ex.Message);
		Assert.Contains(ex.Partial.Trace, l => l.StartsWith("> SELECT 2PAY.SYS.DDF01"));
		Assert.Contains(ex.Partial.Trace, l => l.Contains("6A82") && l.Contains("not found"));
	}

	[Fact]
	public void Card_reader_tab_reads_a_scripted_card_and_offers_export_without_a_To_Parser_action()
	{
		Exception? failure = null;
		var t = new Thread(() =>
		{
			try
			{
				using var form = new CardReaderForm
				{
					ListOverride = () => new[] { "Scripted reader" },
					ConnectOverride = _ => VisaContactless()
				};
				form.RefreshReaders();

				var r = form.ReadCard();
				Assert.NotNull(r);
				Assert.Equal(2, r!.Records.Count);

				var buttons = AllControls(form).OfType<Button>().GroupBy(b => b.Text).ToDictionary(g => g.Key, g => g.First());
				Assert.DoesNotContain("To Parser", buttons.Keys);
				Assert.True(buttons["Save XEMV"].Enabled);
				string xemv = CardReaderForm.XemvOf(r);
				Assert.StartsWith("XEMV9102", xemv);

				var boxes = AllControls(form).OfType<RichTextBox>().ToList();
				Assert.Single(boxes);
				Assert.Contains(boxes, b => b.Text.Contains("GET PROCESSING OPTIONS"));
				Assert.Contains("DGI: 0101", new EmvTlvParser().FormatOutput(new EmvTlvParser().ParseEmvData(xemv)));
			}
			catch (Exception ex) { failure = ex; }
		});
		t.SetApartmentState(ApartmentState.STA);
		t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	[Fact]
	public void Prompted_application_remains_selected_in_the_application_dropdown()
	{
		Exception? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				const string secondAid = "A0000000041010";
				using var form = new CardReaderForm
				{
					ListOverride = () => new[] { "Scripted reader" },
					ApplicationSelectorOverride = _ => secondAid,
					ConnectOverride = _ => MultipleApplicationCard(secondAid)
				};
				form.RefreshReaders();
				var result = form.ReadCard();
				Assert.Equal(secondAid, result!.Aid);
				Assert.Equal(secondAid, form.SelectedAid);
			}
			catch (Exception ex) { failure = ex; }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start(); thread.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	private static ScriptedCard MultipleApplicationCard(string secondAid)
	{
		var card = new ScriptedCard();
		string entries = T("61", T("4F", Aid) + T("50", NameHex("Visa"))) +
			T("61", T("4F", secondAid) + T("50", NameHex("Mastercard")));
		card.Script[SelectApdu(NameHex(EmvCardReader.PpseName))] = T("6F", T("A5", T("BF0C", entries))) + "9000";
		card.Script[SelectApdu(secondAid)] = T("6F", T("84", secondAid) + T("A5", T("50", NameHex("Mastercard")))) + "9000";
		card.Dynamic = apdu => apdu.StartsWith("80A8") ? T("80", "0000") + "9000" : null;
		return card;
	}

	private static IEnumerable<Control> AllControls(Control root)
	{
		foreach (Control c in root.Controls) { yield return c; foreach (var d in AllControls(c)) yield return d; }
	}
}

public class ReaderErrorTests
{
	[Fact]
	public void No_card_in_the_reader_is_reported_in_the_banner_and_status_without_running()
	{
		Exception? failure = null;
		var t = new Thread(() =>
		{
			try
			{
				using var form = new CardReaderForm
				{
					ListOverride = () => new[] { "Empty reader" },
					ConnectOverride = _ => throw new PcscException(0x8010000C)   // SCARD_E_NO_SMARTCARD
				};
				form.RefreshReaders();
				Assert.Null(form.ReadCard());
				Assert.Equal("No card in the reader.", form.LastReaderError);
				Assert.StartsWith("NO CARD", form.VerdictText);
				Assert.Null(form.RunTransaction());
				Assert.StartsWith("NO CARD", form.VerdictText);
			}
			catch (Exception ex) { failure = ex; }
		});
		t.SetApartmentState(ApartmentState.STA);
		t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}
}

public class CardholderDataCheckTests
{
	private const string Pan = "4761340000000019", Aid = "A0000000031010";
	private static string T(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;
	private static string NameHex(string s) => HexUtil.Hex(System.Text.Encoding.ASCII.GetBytes(s));
	private static string SelectApdu(string nameHex) => "00A40400" + (nameHex.Length / 2).ToString("X2") + nameHex + "00";

	private sealed class Card : ICardTransport
	{
		public string Record = "";
		public string Name => "Scripted"; public string Atr => "3B00";
		public byte[] Transmit(byte[] apdu)
		{
			string a = HexUtil.Hex(apdu);
			string resp =
				a == SelectApdu(NameHex(EmvCardReader.PpseName)) ? T("6F", T("84", NameHex(EmvCardReader.PpseName)) + T("A5", T("BF0C", T("61", T("4F", Aid))))) + "9000" :
				a == SelectApdu(Aid) ? T("6F", T("84", Aid) + T("A5", T("50", NameHex("VISA")))) + "9000" :
				a.StartsWith("80A80000") ? T("77", T("82", "2000") + T("94", "08010100")) + "9000" :
				a == "00B2010C00" ? T("70", Record) + "9000" : "6A82";
			return HexUtil.Bytes(resp);
		}
		public void Dispose() { }
	}

	private static List<EmvCardReader.DataCheck> Checks(string record)
		=> EmvCardReader.Read(new Card { Record = record }, new ReadOptions { GetData = false, Interface = ReadInterface.Contact }).DataChecks;

	private static StageResult Stage(string record)
		=> EmvCardReader.Read(new Card { Record = record }, new ReadOptions { GetData = false, Interface = ReadInterface.Contact }).Stages.Single(s => s.Name == "Cardholder data");   // the contact rules: over contactless the name is optional

	[Fact]
	public void Well_formed_PAN_expiry_and_name_pass()
	{
		string rec = T("5A", Pan) + T("5F24", "301231") + T("5F25", "260101") + T("57", Pan + "D30122011000031200000F") + T("5F20", NameHex("TEST/CARD"));
		var s = Stage(rec);
		Assert.Equal(StageStatus.Pass, s.Status);
		Assert.All(Checks(rec), c => Assert.True(c.Ok, c.Point + ": " + c.Note));
	}

	[Fact]
	public void A_name_without_the_separator_is_flagged()
	{
		string rec = T("5A", Pan) + T("5F24", "301231") + T("5F20", NameHex("TEST CARD"));
		var s = Stage(rec);
		Assert.Equal(StageStatus.Fail, s.Status);
		Assert.Contains("Cardholder name (5F20): NO SEPARATOR", s.Summary);
		Assert.Contains(Checks(rec), c => c.Point == "Cardholder name (5F20)" && !c.Ok && c.Note.Contains("SURNAME/FIRST NAME"));
	}

	[Fact]
	public void A_wrong_check_digit_and_an_expired_date_are_flagged_separately()
	{
		string rec = T("5A", "4761340000000018") + T("5F24", "200131") + T("5F20", NameHex("TEST/CARD"));
		var s = Stage(rec);
		Assert.Equal(StageStatus.Fail, s.Status);
		var checks = Checks(rec);
		Assert.Contains(checks, c => c.Point == "Card number (5A)" && !c.Ok && c.Note.Contains("Luhn"));
		Assert.Contains(checks, c => c.Point == "Expiry (5F24)" && !c.Ok && c.Note.Contains("expired"));
		Assert.Contains(checks, c => c.Point == "Cardholder name (5F20)" && c.Ok);
	}

	[Fact]
	public void Track_2_that_disagrees_with_5A_or_5F24_is_flagged()
	{
		string rec = T("5A", Pan) + T("5F24", "301231") + T("57", "4761340000000027" + "D29122011000031200000F") + T("5F20", NameHex("TEST/CARD"));
		var checks = Checks(rec);
		Assert.Contains(checks, c => c.Point == "Card number in track 2 (57)" && !c.Ok);
		Assert.Contains(checks, c => c.Point == "Expiry in track 2 (57)" && !c.Ok);
	}
}

public class TransactionReportTests
{
	[Fact]
	public void Report_is_a_valid_docx_with_identity_page_results_table_and_linked_details()
	{
		var t = CdaAndLogTests.RunFull("0123456789ABCDEFFEDCBA9876543210");
		byte[] docx = TransactionReport.Build(t.Read, t, "TRANSACTION APPROVED — test", new ReadOptions(), new LiveTransactionOptions { ImkAc = "0123456789ABCDEFFEDCBA9876543210" });

		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docx));
		var names = zip.Entries.Select(e => e.FullName).ToList();
		Assert.Contains("[Content_Types].xml", names);
		Assert.Contains("word/document.xml", names);
		Assert.Contains("word/styles.xml", names);

		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		string xml = reader.ReadToEnd();
		new System.Xml.XmlDocument().LoadXml(xml);   // well formed

		// page 1
		Assert.Contains("47613400XXXX0019", xml);                 // PAN, masked
		Assert.DoesNotContain("4761340000000019", xml);           // the full PAN appears nowhere, not even in APDU dumps
		Assert.Contains("12/30 (MM/YY)", xml);                    // expiry
		Assert.Contains(">Name on card<", xml);                   // name row (the scripted card carries no 5F20)
		Assert.Contains(">PSN<", xml);
		Assert.Contains("A0000000031010", xml);                   // AID
		Assert.Contains(">Visa<", xml);                           // scheme
		Assert.Contains(">PASS<", xml);                           // verdict is PASS or FAIL
		Assert.DoesNotContain("TRANSACTION APPROVED — test", xml);   // the verdict section carries PASS / FAIL only
		Assert.DoesNotContain("0E4C92", xml);                     // content in black; only fail and warn colours
		using var sr2 = new StreamReader(zip.GetEntry("word/styles.xml")!.Open());
		string styles = sr2.ReadToEnd();
		Assert.Contains("Cambria", styles);
		Assert.Contains("<w:noProof/>", styles);
		Assert.Contains("word/settings.xml", names);
		Assert.Contains("w:type=\"page\"", xml);                  // page breaks

		// results table with one hyperlink per stage, and matching bookmarks
		foreach (var (s, i) in t.Read.Stages.Select((s, i) => (s, i + 1)))
		{
			Assert.Contains($"w:anchor=\"stage{i}\"", xml);
			Assert.Contains($"w:name=\"stage{i}\"", xml);
			Assert.Contains(System.Security.SecurityElement.Escape(s.Name)!, xml);
		}
		Assert.Contains("GENERATE AC (ARQC + CDA)", xml);         // the APDU trace is in the details
		Assert.Contains("back to the results table", xml);
	}

	[Fact]
	public void Every_stage_has_an_explanation()
	{
		foreach (var name in new[] { "Reset and ATR", "Application selection", "Transaction log", "GPO and records", "GET DATA", "Cardholder data", "Processing restrictions",
			"Offline data authentication", "Dynamic data authentication", "Terminal risk management", "Terminal action analysis", "Cardholder verification",
			"First GENERATE AC with CDA", "Cryptogram validation", "Issuer authentication", "Second GENERATE AC (unable to go online)", "Issuer script (before final GENERATE AC)" })
			Assert.NotEqual("One step of the transaction flow.", TransactionReport.Describe(name));
	}
}

public class ReportVerdictTests
{
	[Fact]
	public void A_failed_stage_makes_the_verdict_FAIL_even_when_the_transaction_was_approved()
	{
		var t = CdaAndLogTests.RunFull("0123456789ABCDEFFEDCBA9876543210");
		Assert.True(t.TcVerified);
		t.Read.Stages.Add(new StageResult { Name = "Cardholder data", Status = StageStatus.Fail, Summary = "Cardholder name (5F20): NO SEPARATOR" });
		byte[] docx = TransactionReport.Build(t.Read, t, "TRANSACTION APPROVED — ARQC verified", new ReadOptions(), null);
		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docx));
		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		string xml = reader.ReadToEnd();
		int heading = xml.IndexOf(">Verdict<", StringComparison.Ordinal);
		int next = xml.IndexOf(">Terminal Details<", heading, StringComparison.Ordinal);
		string verdictSection = xml.Substring(heading, next - heading);
		Assert.Contains(">FAIL<", verdictSection);
		Assert.DoesNotContain(">PASS<", verdictSection);
		Assert.DoesNotContain("Cardholder", verdictSection);            // no reasons in the verdict section
		Assert.DoesNotContain("NO SEPARATOR", verdictSection);
	}
}

public class ReportDetailsTests
{
	[Fact]
	public void Failed_PAN_expiry_or_name_checks_turn_their_rows_red_with_the_reason()
	{
		var t = CdaAndLogTests.RunFull("0123456789ABCDEFFEDCBA9876543210");
		t.Read.DataChecks.Add(new EmvCardReader.DataCheck { Point = "Cardholder name (5F20)", Ok = false, Note = "NO SEPARATOR: expected SURNAME/FIRST NAME with \"/\"" });
		byte[] docx = TransactionReport.Build(t.Read, t, "x", new ReadOptions(), null);
		using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(docx));
		using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
		string xml = reader.ReadToEnd();
		Assert.Contains(">Card Details<", xml);
		Assert.Contains(">Terminal Details<", xml);
		int name = xml.IndexOf(">Name on card<", StringComparison.Ordinal);
		string row = xml.Substring(name, 900);
		Assert.Contains("A01E1E", row);                  // red
		Assert.Contains("NO SEPARATOR", row);
		int pan = xml.IndexOf(">PAN<", StringComparison.Ordinal);
		Assert.DoesNotContain("A01E1E", xml.Substring(pan, 400));   // the PAN row stays black
	}

	[Fact]
	public void Report_file_name_is_PAN_date_time_and_verdict()
	{
		Exception? failure = null;
		var th = new Thread(() =>
		{
			try
			{
				using var form = new CardReaderForm { ListOverride = () => new[] { "Scripted reader" }, ConnectOverride = _ => CardReaderTests.VisaContactless() };
				form.RefreshReaders();
				form.ReadCard();
				Assert.Matches(@"^47613400XXXX0019_\d{2}_\d{2}_\d{4}_\d{2}_\d{2}_\d{2}_(PASS|FAIL)\.docx$", form.ReportFileName);
			}
			catch (Exception ex) { failure = ex; }
		});
		th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}
}

public class SavedPathLinkTests
{
	[Fact]
	public void After_saving_a_report_the_folder_is_shown_as_a_clickable_link()
	{
		Exception? failure = null;
		var th = new Thread(() =>
		{
			try
			{
				using var form = new CardReaderForm { ListOverride = () => new[] { "Scripted reader" }, ConnectOverride = _ => CardReaderTests.VisaContactless() };
				form.RefreshReaders();
				form.ReadCard();
				string dir = Path.Combine(Path.GetTempPath(), "tlv_report_" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(dir);
				string file = Path.Combine(dir, form.ReportFileName);
				form.SaveReportTo(file);
				Assert.True(File.Exists(file));
				Assert.Equal($"Saved → {dir}  (click to open)", form.SavedPathText);
				var link = (LinkLabel)typeof(CardReaderForm).GetField("lblSavedPath", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(form)!;
				Assert.Single(link.Links);
				Assert.Equal(dir, link.Links[0].LinkData);
			}
			catch (Exception ex) { failure = ex; }
		});
		th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}
}
