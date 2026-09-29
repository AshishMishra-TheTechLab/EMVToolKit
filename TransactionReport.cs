using System.IO.Compression;
using System.Text;
using System.Xml;

namespace TLV_Parser
{
	// A Word (.docx) report of a card read or transaction, written as plain
	// WordprocessingML inside a zip: no Office or NuGet dependency.
	//   page 1  card identity and the verdict
	//   page 2  results table, each stage linked to its detail section
	//   then    one section per stage: what the step does, the result, the trace
	public static class TransactionReport
	{
		public static byte[] Build(CardReadResult r, LiveTransactionResult? txn, string verdict, ReadOptions read, LiveTransactionOptions? keys)
		{
			var body = new StringBuilder();
			var img = r.Image;
			string pan = MaskPan(img?.PanDigits) ?? "—";
			// The full PAN never reaches the file: every run of text, including the
			// APDU dumps and certificate lines, has it replaced by the masked form.
			_maskFrom = img?.PanDigits; _maskTo = pan;
			string expiry = img?.Expiry is { Length: 6 } e ? $"{e.Substring(2, 2)}/{e.Substring(0, 2)} (MM/YY)" : "—";
			string name = Ascii(img?.First("5F20")) is { Length: > 0 } n ? n : "—";
			string psn = img?.Psn ?? "—";
			string aid = r.Aid.Length > 0 ? r.Aid : "—";
			string scheme = img?.SchemeName ?? "—";
			string product = Ascii(img?.First("9F12")) is { Length: > 0 } p ? p : Ascii(img?.First("50")) is { Length: > 0 } l ? l : r.Label.Length > 0 ? r.Label : "—";
			var verdictStatus = VerdictStatus(r, txn);

			// ── Page 1: identity and verdict ──────────────────────────────
			body.Append(Para("EMV Transaction Report", "Title"));
			body.Append(KeyValueTable(new[]
			{
				("Report", txn != null ? "Transaction" : "Card read"),
				("Date", DateTime.Now.ToString("dddd, d MMMM yyyy")),
				("Time", DateTime.Now.ToString("HH:mm")),
				("Reader", r.Reader.Length > 0 ? r.Reader : "—"),
				("Interface", r.Interface.Length > 0 ? r.Interface : "—")
			}));
			body.Append(Para("Card Details", "Heading1"));
			// A failed cardholder-data check turns its row red and adds the reason.
			string? Bad(params string[] points) => r.DataChecks.FirstOrDefault(c => !c.Ok && points.Contains(c.Point))?.Note;
			body.Append(KeyValueTable(new[]
			{
				("PAN", pan, Bad("Card number (5A)", "Card number in track 2 (57)")),
				("Expiry", expiry, Bad("Expiry (5F24)", "Expiry in track 2 (57)", "Effective date (5F25)")),
				("Name on card", name, Bad("Cardholder name (5F20)")),
				("PSN", psn, null),
				("AID", aid, null), ("Scheme", scheme, null), ("Product", product, null),
				("ATR", r.Atr.Length > 0 ? r.Atr : "—", null),
				("Applications listed", r.Aids.Count > 0 ? string.Join(", ", r.Aids.Select(a => r.AidLabels.TryGetValue(a, out var lb) && lb.Length > 0 ? $"{a} ({lb})" : a)) : "—", null)
			}));
			body.Append(Para("Verdict", "Heading1"));
			body.Append(VerdictBox(verdict, verdictStatus, r.Stages));
			int pass = r.Stages.Count(s => s.Status == StageStatus.Pass), fail = r.Stages.Count(s => s.Status == StageStatus.Fail), warn = r.Stages.Count(s => s.Status == StageStatus.Warn);
			body.Append(Para($"{r.Stages.Count} stages: {pass} passed, {fail} failed, {warn} with warnings, {r.Stages.Count - pass - fail - warn} informational or not run.", "Normal"));
			body.Append(Para("Terminal Details", "Heading1"));
			var terminal = new List<(string, string)>
			{
				("Amount (9F02)", read.Amount), ("Country (9F1A)", read.Country), ("Currency (5F2A)", read.Currency),
				("Unpredictable number (9F37)", r.Un.Length > 0 ? r.Un : "—"), ("Floor limit", read.FloorLimit),
				("TAC-Denial / Online / Default", $"{read.TacDenial} / {read.TacOnline} / {read.TacDefault}"),
				("TVR (95) at the end", r.Tvr + (EmvCardReader.TvrText(r.Tvr).Any() ? ": " + string.Join(", ", EmvCardReader.TvrText(r.Tvr)) : ": no bits set")),
				("Terminal action analysis", r.TerminalDecision.Length > 0 ? $"request {r.TerminalDecision}" : "—")
			};
			if (keys != null)
			{
				terminal.Add(("IMK-AC / SMI / SMC (KCV)", $"{Kcv(keys.ImkAc)} / {Kcv(keys.ImkSmi)} / {Kcv(keys.ImkSmc)}"));
				terminal.Add(("First GENERATE AC request", keys.FirstAc.ToString()));
				terminal.Add(("ARPC", keys.Arpc == ArpcChoice.Method2 ? "method 2, CSU " + keys.Csu : keys.Arpc == ArpcChoice.Method1 ? "method 1, ARC " + keys.Arc : "auto by CVN"));
				terminal.Add(("Issuer script", keys.Script == ScriptChoice.None ? "none" : $"{keys.Script} {(keys.ScriptTiming == ScriptTiming.BeforeFinalAc ? "before" : "after")} the final GENERATE AC"));
				terminal.Add(("Offline PIN", keys.OfflinePin.Length > 0 ? "entered" : "not entered"));
			}
			body.Append(KeyValueTable(terminal));
			body.Append(PageBreak());

			// ── Page 2: results table ─────────────────────────────────────
			body.Append(Para("Results", "Heading1"));
			body.Append(Para("Each stage is one step of the transaction as a terminal and issuer host perform it. Click a stage name for its details and the commands exchanged with the card.", "Normal"));
			body.Append(ResultsTable(r.Stages));
			if (txn != null && txn.Summary.Count > 0)
			{
				body.Append(Para("Transaction summary", "Heading2"));
				foreach (var line in txn.Summary) body.Append(Para(line, "Normal"));
			}
			body.Append(PageBreak());

			// ── Details ──────────────────────────────────────────────────
			body.Append(Para("Details", "Heading1"));
			for (int i = 0; i < r.Stages.Count; i++)
			{
				var s = r.Stages[i];
				body.Append(Bookmark($"stage{i + 1}", i + 1));
				body.Append(Para($"{i + 1}. {s.Name} — {StatusText(s.Status)}", "Heading2", StatusColor(s.Status)));
				body.Append(Para("What this step does", "Heading3"));
				body.Append(Para(Describe(s.Name), "Normal"));
				body.Append(Para("Result", "Heading3"));
				body.Append(Para(s.Summary, "Normal", StatusColor(s.Status), bold: true));
				if (s.Evidence.Count > 0)
				{
					body.Append(Para("Commands and working", "Heading3"));
					foreach (var line in s.Evidence) body.Append(Mono(line));
				}
				body.Append(BackLink());
			}
			if (r.Warnings.Count > 0)
			{
				body.Append(Para("Warnings", "Heading2"));
				foreach (var w in r.Warnings) body.Append(Para(w, "Normal", "B45309"));
			}
			body.Append(Bookmark("top", 9999));

			var bytes = Package(Document(body.ToString()));
			_maskFrom = null; _maskTo = null;
			return bytes;
		}

		// ── Stage explanations, in plain words ────────────────────────────
		public static string Describe(string stage)
		{
			string key = stage.Split(" (")[0].Split(" with ")[0];
			return key switch
			{
				"Reset and ATR" => "The reader powers the card and receives the Answer To Reset, which tells the terminal the card's protocol and timing parameters.",
				"Application selection" => "The terminal reads the card's payment directory (PSE for contact, PPSE for contactless), lists the applications it finds and selects one with SELECT. The card answers with its File Control Information, including the data it needs for the next step (PDOL).",
				"Transaction log" => "If the card keeps a transaction log (tag 9F4D), the terminal reads its format (9F4F) and the log records, and decodes each entry.",
				"GPO and records" => "GET PROCESSING OPTIONS starts the transaction. The card returns the Application Interchange Profile (what it supports) and the Application File Locator (which records to read). The terminal then reads every record listed.",
				"GET DATA" => "The terminal asks the card for counters that are not in the records: the Application Transaction Counter, the last online ATC, the PIN try counter, and any scheme-specific control objects.",
				"Cardholder data" => "The card number, expiry date and cardholder name are checked for form and consistency: Luhn check digit, real date in the future, track 2 agreeing with the chip data, and the surname/first-name separator in the name.",
				"Processing restrictions" => "The terminal checks that the mandatory data is present, that the card's application version matches the terminal's, that the Application Usage Control permits this kind of transaction at this kind of terminal in this country, and that the card is within its dates. Anything found sets a bit in the Terminal Verification Results.",
				"Offline data authentication" => "The card's certificates are verified offline: the scheme CA key recovers the issuer public key from the issuer certificate, the issuer key recovers the ICC public key from the ICC certificate, and the signed static data is checked. This proves the card data was signed by the issuer.",
				"Dynamic data authentication" => "The terminal sends INTERNAL AUTHENTICATE with fresh data (the DDOL). The card signs it with its private key and the terminal verifies the signature with the ICC public key, proving the card is genuine and not a copy.",
				"Terminal risk management" => "The terminal applies its own risk rules: the floor limit, whether this is a new card, and velocity checking (how many transactions the card has done offline since it last went online, against the card's lower and upper limits). Findings set TVR bits.",
				"Terminal action analysis" => "The TVR is compared with the card's Issuer Action Codes and the terminal's Terminal Action Codes to decide what to ask the card for: decline offline (AAC), go online (ARQC), or approve offline (TC).",
				"Cardholder verification" => "The card's CVM list says how to verify the cardholder for this amount and terminal. Offline PIN is sent to the card with VERIFY (plaintext, or enciphered with the card's public key after GET CHALLENGE); online PIN, signature or no CVM are recorded. The outcome goes into CVM Results (9F34) and the TVR.",
				"First GENERATE AC" => "The terminal asks the card for a cryptogram of the requested type. The card runs its own risk checks and answers with the Cryptogram Information Data (what it decided), the ATC, the Application Cryptogram and the Issuer Application Data. With CDA the response is signed by the card and the signature is verified with the ICC key.",
				"Cryptogram validation" => "What the issuer host does when the ARQC arrives: derive the card's master key from the issuer master key with the PAN and PSN, derive the session key, rebuild the MAC input and check that the cryptogram matches. Every recognised method is tried and the one the card uses is reported.",
				"Issuer authentication" => "The host answers with an ARPC computed from the ARQC and the response code (or CSU). It reaches the card through EXTERNAL AUTHENTICATE, or inside tag 91 of the second GENERATE AC data when the card does not support EXTERNAL AUTHENTICATE. A correct ARPC proves to the card that the genuine issuer approved.",
				"Second GENERATE AC" => "The terminal completes the transaction by asking the card for a Transaction Certificate. The card returns a TC if issuer authentication succeeded and its rules allow; otherwise an AAC. The host verifies the TC the same way as the ARQC.",
				"Issuer script" => "An issuer script command (for example PIN UNBLOCK or APPLICATION UNBLOCK) is sent with a MAC computed under the secure-messaging session key derived from the IMK-SMI. Tag 71 scripts run before the final GENERATE AC, tag 72 scripts after it. The card accepts the command only if the MAC is right.",
				_ => "One step of the transaction flow."
			};
		}

		// ── WordprocessingML pieces ───────────────────────────────────────
		[ThreadStatic] private static string? _maskFrom, _maskTo;

		// First 8 and last 4 digits kept, the middle replaced by X: 47613400XXXX0019.
		public static string? MaskPan(string? pan)
		{
			if (string.IsNullOrEmpty(pan)) return pan;
			if (pan.Length <= 12) return new string('X', pan.Length);
			return pan.Substring(0, 8) + new string('X', pan.Length - 12) + pan.Substring(pan.Length - 4);
		}

		private static string Esc(string s)
		{
			s ??= "";
			if (_maskFrom is { Length: > 12 } && _maskTo != null) s = s.Replace(_maskFrom, _maskTo, StringComparison.OrdinalIgnoreCase);
			return System.Security.SecurityElement.Escape(s) ?? "";
		}

		private static string Run(string text, string? color = null, bool bold = false, bool mono = false, string? size = null)
		{
			var rpr = new StringBuilder("<w:rPr>");
			if (bold) rpr.Append("<w:b/>");
			if (color != null) rpr.Append($"<w:color w:val=\"{color}\"/>");
			if (size != null) rpr.Append($"<w:sz w:val=\"{size}\"/>");
			rpr.Append("</w:rPr>");
			return $"<w:r>{rpr}<w:t xml:space=\"preserve\">{Esc(text)}</w:t></w:r>";
		}

		private static string Para(string text, string style, string? color = null, bool bold = false)
			=> $"<w:p><w:pPr><w:pStyle w:val=\"{style}\"/></w:pPr>{Run(text, color, bold)}</w:p>";

		private static string Mono(string text)
			=> $"<w:p><w:pPr><w:pStyle w:val=\"Code\"/></w:pPr>{Run(text, size: "18")}</w:p>";

		private static string PageBreak() => "<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>";

		private static string Bookmark(string name, int id) => $"<w:p><w:pPr><w:spacing w:before=\"0\" w:after=\"0\"/></w:pPr><w:bookmarkStart w:id=\"{id}\" w:name=\"{name}\"/><w:bookmarkEnd w:id=\"{id}\"/></w:p>";

		private static string Link(string anchor, string text, string? color = null)
			=> $"<w:hyperlink w:anchor=\"{anchor}\" w:history=\"1\"><w:r><w:rPr><w:rStyle w:val=\"Hyperlink\"/>{(color != null ? $"<w:color w:val=\"{color}\"/>" : "")}</w:rPr><w:t xml:space=\"preserve\">{Esc(text)}</w:t></w:r></w:hyperlink>";

		private static string BackLink() => $"<w:p><w:pPr><w:pStyle w:val=\"Normal\"/></w:pPr>{Link("results", "↑ back to the results table")}</w:p>";

		private static string Cell(string inner, string? shade = null, string width = "2400")
			=> $"<w:tc><w:tcPr><w:tcW w:w=\"{width}\" w:type=\"dxa\"/>{(shade != null ? $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{shade}\"/>" : "")}</w:tcPr>{inner}</w:tc>";

		private const string TableBorders = "<w:tblBorders><w:top w:val=\"single\" w:sz=\"4\" w:color=\"D0D5DD\"/><w:left w:val=\"single\" w:sz=\"4\" w:color=\"D0D5DD\"/><w:bottom w:val=\"single\" w:sz=\"4\" w:color=\"D0D5DD\"/><w:right w:val=\"single\" w:sz=\"4\" w:color=\"D0D5DD\"/><w:insideH w:val=\"single\" w:sz=\"4\" w:color=\"D0D5DD\"/><w:insideV w:val=\"single\" w:sz=\"4\" w:color=\"D0D5DD\"/></w:tblBorders>";

		private static string KeyValueTable(IEnumerable<(string Key, string Value)> rows) => KeyValueTable(rows.Select(x => (x.Key, x.Value, (string?)null)));

		// A row with a problem note is written in red with the note after the value.
		private static string KeyValueTable(IEnumerable<(string Key, string Value, string? Problem)> rows)
		{
			var sb = new StringBuilder($"<w:tbl><w:tblPr><w:tblW w:w=\"9600\" w:type=\"dxa\"/>{TableBorders}<w:tblCellMar><w:left w:w=\"100\" w:type=\"dxa\"/><w:right w:w=\"100\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"6600\"/></w:tblGrid>");
			foreach (var (k, v, problem) in rows)
			{
				bool bad = problem != null;
				sb.Append("<w:tr>")
				  .Append(Cell(Para(k, "Normal", bad ? StatusColor(StageStatus.Fail) : null, bold: true), bad ? StatusShade(StageStatus.Fail) : "F2F2F2", "3000"))
				  .Append(Cell(Para(bad ? $"{v}  — {problem}" : v, "Normal", bad ? StatusColor(StageStatus.Fail) : null, bold: bad), bad ? StatusShade(StageStatus.Fail) : null, "6600"))
				  .Append("</w:tr>");
			}
			return sb.Append("</w:tbl>").Append(Para("", "Normal")).ToString();
		}

		private static string ResultsTable(IReadOnlyList<StageResult> stages)
		{
			var sb = new StringBuilder($"<w:p><w:bookmarkStart w:id=\"9000\" w:name=\"results\"/><w:bookmarkEnd w:id=\"9000\"/></w:p><w:tbl><w:tblPr><w:tblW w:w=\"9600\" w:type=\"dxa\"/>{TableBorders}<w:tblCellMar><w:left w:w=\"100\" w:type=\"dxa\"/><w:right w:w=\"100\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid><w:gridCol w:w=\"500\"/><w:gridCol w:w=\"2900\"/><w:gridCol w:w=\"1100\"/><w:gridCol w:w=\"5100\"/></w:tblGrid>");
			sb.Append("<w:tr><w:trPr><w:tblHeader/></w:trPr>")
			  .Append(Cell(Para("#", "Normal", bold: true), "E7E6E6", "500"))
			  .Append(Cell(Para("Stage", "Normal", bold: true), "E7E6E6", "2900"))
			  .Append(Cell(Para("Status", "Normal", bold: true), "E7E6E6", "1100"))
			  .Append(Cell(Para("Result", "Normal", bold: true), "E7E6E6", "5100"))
			  .Append("</w:tr>");
			for (int i = 0; i < stages.Count; i++)
			{
				var s = stages[i];
				sb.Append("<w:tr>")
				  .Append(Cell(Para((i + 1).ToString(), "Normal"), null, "500"))
				  .Append(Cell($"<w:p>{Link($"stage{i + 1}", s.Name)}</w:p>", null, "2900"))
				  .Append(Cell(Para(StatusText(s.Status), "Normal", StatusColor(s.Status), bold: true), StatusShade(s.Status), "1100"))
				  .Append(Cell($"<w:p>{Run(s.Summary)}  {Link($"stage{i + 1}", "details")}</w:p>", null, "5100"))
				  .Append("</w:tr>");
			}
			return sb.Append("</w:tbl>").Append(Para("", "Normal")).ToString();
		}

		// PASS or FAIL, nothing else: one failed stage fails the report even if
		// the transaction itself was approved afterwards.
		private static string VerdictBox(string verdict, StageStatus status, IReadOnlyList<StageResult> stages)
		{
			bool fail = status == StageStatus.Fail;
			string headline = fail ? "FAIL" : "PASS";
			string reason = fail
				? "Failed: " + string.Join("; ", stages.Where(s => s.Status == StageStatus.Fail).Select(s => s.Name))
				: verdict;
			return $"<w:tbl><w:tblPr><w:tblW w:w=\"9600\" w:type=\"dxa\"/>{TableBorders}<w:tblCellMar><w:top w:w=\"120\" w:type=\"dxa\"/><w:left w:w=\"160\" w:type=\"dxa\"/><w:bottom w:w=\"120\" w:type=\"dxa\"/><w:right w:w=\"160\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid><w:gridCol w:w=\"9600\"/></w:tblGrid><w:tr>"
				 + Cell($"<w:p>{Run(headline, fail ? StatusColor(StageStatus.Fail) : "000000", bold: true, size: "36")}</w:p><w:p>{Run(reason, fail ? StatusColor(StageStatus.Fail) : "000000")}</w:p>", fail ? StatusShade(StageStatus.Fail) : null, "9600") + "</w:tr></w:tbl>" + Para("", "Normal");
		}

		// The one-word verdict used in the report and its file name.
		public static string Verdict(CardReadResult r) => r.Stages.Any(s => s.Status == StageStatus.Fail) ? "FAIL" : "PASS";

		private static StageStatus VerdictStatus(CardReadResult r, LiveTransactionResult? txn)
		{
			return r.Stages.Any(s => s.Status == StageStatus.Fail) ? StageStatus.Fail : StageStatus.Pass;
		}

		private static string StatusText(StageStatus s) => s switch { StageStatus.Pass => "PASS", StageStatus.Fail => "FAIL", StageStatus.Warn => "WARN", StageStatus.Info => "INFO", _ => "NOT RUN" };
		private static string StatusColor(StageStatus s) => s switch { StageStatus.Fail => "A01E1E", StageStatus.Warn => "825000", _ => "000000" };
		private static string? StatusShade(StageStatus s) => s switch { StageStatus.Fail => "FCD7D7", StageStatus.Warn => "FFF3CD", _ => null };

		private static string Ascii(string? hex)
		{
			if (hex == null || !HexUtil.IsHex(hex)) return "";
			try { return Encoding.ASCII.GetString(HexUtil.Bytes(hex)).Trim(); } catch { return ""; }
		}
		private static string Kcv(string key) { try { return key.Length is 32 or 48 ? EmvCrypto.Kcv(key) : "—"; } catch { return "weak key"; } }

		// ── The package ───────────────────────────────────────────────────
		private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

		private static string Document(string body) =>
			$"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"{W}\"><w:body>{body}<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>";

		private static string Styles() =>
			$"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:styles xmlns:w=\"{W}\">" +
			"<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Cambria\" w:hAnsi=\"Cambria\" w:cs=\"Cambria\"/><w:noProof/><w:sz w:val=\"22\"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after=\"100\" w:line=\"264\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>" +
			"<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"60\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"44\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Subtitle\"><w:name w:val=\"Subtitle\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"360\"/></w:pPr><w:rPr><w:sz w:val=\"22\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"320\" w:after=\"120\"/><w:outlineLvl w:val=\"0\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"32\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Heading2\"><w:name w:val=\"heading 2\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"280\" w:after=\"80\"/><w:outlineLvl w:val=\"1\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"26\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Heading3\"><w:name w:val=\"heading 3\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"160\" w:after=\"40\"/><w:outlineLvl w:val=\"2\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"22\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Code\"><w:name w:val=\"Code\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F5F7FA\"/><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr><w:rPr><w:sz w:val=\"18\"/></w:rPr></w:style>" +
			"<w:style w:type=\"character\" w:styleId=\"Hyperlink\"><w:name w:val=\"Hyperlink\"/><w:rPr><w:u w:val=\"single\"/></w:rPr></w:style>" +
			"</w:styles>";

		private static byte[] Package(string documentXml)
		{
			// Fail early on malformed XML rather than hand Word a broken file.
			new XmlDocument().LoadXml(documentXml);
			using var ms = new MemoryStream();
			using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
			{
				Add(zip, "[Content_Types].xml",
					"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
					"<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
					"<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
					"<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>" +
					"<Override PartName=\"/word/settings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml\"/></Types>");
				Add(zip, "_rels/.rels",
					"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
					"<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
				Add(zip, "word/_rels/document.xml.rels",
					"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
					"<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
					"<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings\" Target=\"settings.xml\"/></Relationships>");
				// No spelling or grammar marks: the content is hex, tags and card data.
				Add(zip, "word/settings.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:settings xmlns:w=\"{W}\"><w:hideSpellingErrors/><w:hideGrammaticalErrors/></w:settings>");
				Add(zip, "word/styles.xml", Styles());
				Add(zip, "word/document.xml", documentXml);
			}
			return ms.ToArray();
		}

		private static void Add(ZipArchive zip, string name, string content)
		{
			var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
			using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
			w.Write(content);
		}
	}
}
