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
		public static byte[] Build(CardReadResult r, LiveTransactionResult? txn, string verdict, ReadOptions read, LiveTransactionOptions? keys, IReadOnlyList<IsoMessage>? host = null)
			=> Package(BuildDocumentXml(r, txn, verdict, read, keys, host));

		// The same report as a PDF: the document is rendered from the very XML the .docx carries.
		public static byte[] BuildPdf(CardReadResult r, LiveTransactionResult? txn, string verdict, ReadOptions read, LiveTransactionOptions? keys, IReadOnlyList<IsoMessage>? host = null)
			=> ReportPdf.Render(BuildDocumentXml(r, txn, verdict, read, keys, host), "EMV Transaction Report");

		public static string BuildDocumentXml(CardReadResult r, LiveTransactionResult? txn, string verdict, ReadOptions read, LiveTransactionOptions? keys, IReadOnlyList<IsoMessage>? host = null)
		{
			var body = new StringBuilder();
			var img = r.Image;
			// Steps the operator left out of the plan are not test cases of this run.
			// Order: failures (contact, then contactless), warnings, passes, then the
			// informational and not-run steps; the table and the details share it.
			var stages = Ordered(r.Stages.Where(s => !s.Summary.Contains("Not requested in the transaction plan")), s => StageRank(s.Status), s => s.Name, r.Interface);
			var checks = Ordered(r.Checks, c => CheckRank(c.Status), c => c.Group, r.Interface);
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
				("Report", ReportKind(r, txn)),
				("Date", DateTime.Now.ToString("dddd, d MMMM yyyy")),
				("Time", DateTime.Now.ToString("HH:mm")),
				("User", UserName()),
				("Computer", MachineName()),
				("Reader", r.Reader.Length > 0 ? r.Reader : "—"),
				("Interface", r.Interface.Length > 0 ? InterfaceText(r.Interface) : "—")
			}));
			body.Append(Para("Card Details", "Heading1"));
			// A failed cardholder-data check turns its row red and adds the reason.
			string? Bad(params string[] points) => r.DataChecks.FirstOrDefault(c => !c.Ok && points.Contains(c.Point))?.Note;
			body.Append(KeyValueTable(new[]
			{
				("PAN", Chunk4(pan), Bad("Card number (5A)", "Card number in track 2 (57)")),
				("Expiry", expiry, Bad("Expiry (5F24)", "Expiry in track 2 (57)", "Effective date (5F25)")),
				("Name on card", name, Bad("Cardholder name (5F20)")),
				("PSN", psn, null),
				("AID", aid, null), ("Scheme", scheme, null), ("Product", product, null),
				("ATR", r.Atr.Length > 0 ? r.Atr : "—", null),
				("Applications listed", r.Aids.Count > 0 ? string.Join(", ", r.Aids.Select(a => r.AidLabels.TryGetValue(a, out var lb) && lb.Length > 0 ? $"{a} ({lb})" : a)) : "—", null)
			}));
			body.Append(Para("Verdict", "Heading1"));
			body.Append(VerdictBox(verdictStatus));
			int pass = stages.Count(s => s.Status == StageStatus.Pass), fail = stages.Count(s => s.Status == StageStatus.Fail), warn = stages.Count(s => s.Status == StageStatus.Warn);
			body.Append(Para("Terminal Details", "Heading1"));
			var terminal = new List<(string, string)>
			{
				("Amount (9F02)", AmountText(read.Amount, read.Currency)), ("Country (9F1A)", CountryText(read.Country)), ("Currency (5F2A)", CurrencyText(read.Currency)),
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
				terminal.Add(("Issuer script", keys.Script == ScriptChoice.None ? "N/A" : $"{keys.Script} {(keys.ScriptTiming == ScriptTiming.BeforeFinalAc ? "before" : "after")} the final GENERATE AC"));
				terminal.Add(("Offline PIN", keys.OfflinePin.Length > 0 ? "entered" : "N/A"));
				terminal.Add(("Issuer authentication / second GENERATE AC", $"{(keys.IssuerAuthentication ? "yes" : "N/A")} / {(keys.SecondGenerateAc ? "yes" : "N/A")}"));
				terminal.Add(("Magnetic stripe test cases", keys.Magstripe is { } ms && (ms.Track1.Length > 0 || ms.Track2.Length > 0) ? $"track 1 {(ms.Track1.Length > 0 ? "entered" : "N/A")}, track 2 {(ms.Track2.Length > 0 ? "entered" : "N/A")}, CVV offsets track 1 {(ms.Track1Offset?.ToString() ?? "N/A")} / track 2 {(ms.Track2Offset?.ToString() ?? "N/A")}" : "N/A"));
			}
			body.Append(KeyValueTable(terminal));
			body.Append(Para("Test cases performed", "Heading1"));
			body.Append(TestCasesTable(r, txn, stages));
			body.Append(PageBreak());

			// ── Page 2: results table ─────────────────────────────────────
			if (r.OfflineTests.Count > 0)
			{
				body.Append(Para("Offline cryptography tests", "Heading1"));
				body.Append(Para("Each test ran on its own and has its own verdict; its steps are in the results under the test's name.", "Normal"));
				body.Append(OfflineTestsTable(Ordered(r.OfflineTests, t => StageRank(t.Status), t => t.Interface == "contactless" ? "Contactless" : "Contact", r.Interface)));
			}
			body.Append(Para("Results", "Heading1"));
			body.Append(Para($"{stages.Count} stages: {fail} failed, {warn} with warnings, {pass} passed, {stages.Count - pass - fail - warn} informational or not run. Failures are listed first (contact, then contactless), then warnings, then passes. Click a stage for its details.", "Normal"));
			body.Append(Para("Status: PASS — the step met every requirement. FAIL — it did not; the card fails. WARN — a point to look at that does not fail the card. INFO — the step ran and its values are recorded, but there is nothing to pass or fail (for example the ATR, GET DATA values, or a terminal decision). NOT RUN — the step was not performed (not supported by the card, or not needed).", "Normal", "595959"));
			body.Append(ResultsTable(stages, r.Interface));
			if (txn != null && txn.Summary.Count > 0)
			{
				body.Append(Para("Transaction summary", "Heading2"));
				foreach (var line in txn.Summary) body.Append(Para(line, "Normal"));
			}

			// ── Validation checks ─────────────────────────────────────────
			if (checks.Count > 0)
			{
				int cPass = r.Checks.Count(c => c.Status == PvtStatus.Pass), cFail = r.Checks.Count(c => c.Status == PvtStatus.Fail), cWarn = r.Checks.Count(c => c.Status == PvtStatus.Warn), cNa = r.Checks.Count(c => c.Status == PvtStatus.NotApplicable);
				body.Append(Para("Validation checks", "Heading1"));
				body.Append(Para($"{checks.Count} checks: {cFail} failed, {cWarn} with observations, {cPass} passed, {cNa} not applicable. A failed check fails the card; an observation needs attention but does not by itself fail it.", "Normal", cFail > 0 ? StatusColor(StageStatus.Fail) : null, bold: cFail > 0));
				body.Append(ChecksTable(checks, r.Interface));
			}

			// ── Details ──────────────────────────────────────────────────
			body.Append(Para("Details", "Heading1"));
			for (int i = 0; i < stages.Count; i++)
			{
				var s = stages[i];
				bool problem = s.Status is StageStatus.Fail or StageStatus.Warn;
				body.Append(Bookmark($"stage{i + 1}", i + 1));
				body.Append($"<w:p><w:pPr><w:pStyle w:val=\"Heading2\"/></w:pPr>{Run($"{i + 1}. {s.Name} — {StatusText(s.Status)}   ", StatusColor(s.Status))}{Link("results", "↑ back to the results table", "7A7A7A")}</w:p>");
				if (problem) body.Append(Para(Describe(s.Name), "Normal", "595959"));
				body.Append(Para(s.Summary, "Normal", StatusColor(s.Status), bold: true));
				if (s.Evidence.Count > 0) body.Append(Evidence(s.Evidence));
				if (problem)
				{
					body.Append(Para("Suggested action", "Heading3"));
					body.Append(Para(StageRemedy(s), "Normal"));
				}
			}
			// Passed and not-applicable checks are complete in the table; only the
			// failures and observations get an entry with their findings and remedy.
			if (checks.Any(HasCheckDetails))
			{
				body.Append(Para("Validation check details", "Heading1"));
				for (int i = 0; i < checks.Count; i++)
				{
					var c = checks[i];
					if (!HasCheckDetails(c)) continue;
					var st = CheckStage(c.Status);
					body.Append(Bookmark($"check{i + 1}", 5000 + i));
					body.Append($"<w:p><w:pPr><w:pStyle w:val=\"Heading2\"/></w:pPr>{Run($"{i + 1}. {c.Id} — {CheckText(c.Status)}   ", StatusColor(st))}{Link("checks", "↑ back to the validation checks", "7A7A7A")}</w:p>");
					body.Append(Para(c.Description, "Normal", "595959"));
					foreach (var line in c.Lines) body.Append(Mono(line));
					body.Append(Para("Suggested action", "Heading3"));
					body.Append(Para(PvtChecks.Suggestion(c), "Normal"));
				}
			}
			if (host is { Count: > 0 })
			{
				body.Append(Para("Host messages (ISO 8583, test host)", "Heading2"));
				foreach (var m in host) { foreach (var line in Iso8583.Lines(m)) body.Append(Mono(line)); body.Append(Para("", "Normal")); }
			}
			if (r.Warnings.Count > 0)
			{
				body.Append(Para("Warnings", "Heading2"));
				foreach (var w in r.Warnings) body.Append(Para(w, "Normal", "B45309"));
			}
			body.Append(Bookmark("top", 9999));

			// Glossary: the abbreviations this report uses, in plain words.
			string plain = System.Text.RegularExpressions.Regex.Replace(body.ToString(), "<[^>]+>", " ");
			var terms = Glossary.UsedIn(System.Net.WebUtility.HtmlDecode(plain));
			if (terms.Count > 0)
			{
				body.Append(Para("Glossary", "Heading1"));
				body.Append(Para("The abbreviations used in this report.", "Normal"));
				body.Append(KeyValueTable(terms.Select(t => (t.Term, t.Meaning))));
			}

			var xml = Document(body.ToString());
			_maskFrom = null; _maskTo = null;
			return xml;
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
			=> $"<w:p><w:pPr><w:pStyle w:val=\"Code\"/></w:pPr>{Run(text, size: "16")}</w:p>";

		private static string PageBreak() => "<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>";

		private static string Bookmark(string name, int id) => $"<w:p><w:pPr><w:spacing w:before=\"0\" w:after=\"0\"/></w:pPr><w:bookmarkStart w:id=\"{id}\" w:name=\"{name}\"/><w:bookmarkEnd w:id=\"{id}\"/></w:p>";

		private static string Link(string anchor, string text, string? color = null)
			=> $"<w:hyperlink w:anchor=\"{anchor}\" w:history=\"1\"><w:r><w:rPr><w:rStyle w:val=\"Hyperlink\"/>{(color != null ? $"<w:color w:val=\"{color}\"/>" : "")}</w:rPr><w:t xml:space=\"preserve\">{Esc(text)}</w:t></w:r></w:hyperlink>";

		// Failures first (contact, then contactless), then warnings, passes and the rest;
		// within a block the run order is kept.
		private static List<T> Ordered<T>(IEnumerable<T> items, Func<T, int> rank, Func<T, string> name, string runInterface) =>
			items.Select((x, i) => (x, i)).OrderBy(p => rank(p.x)).ThenBy(p => IfaceRank(name(p.x), runInterface)).ThenBy(p => p.i).Select(p => p.x).ToList();

		private static int IfaceRank(string name, string runInterface) =>
			name.StartsWith("Contactless", StringComparison.OrdinalIgnoreCase) ? 1 : name.StartsWith("Contact", StringComparison.OrdinalIgnoreCase) ? 0 : runInterface == "contactless" ? 1 : 0;

		private static int StageRank(StageStatus s) => s switch { StageStatus.Fail => 0, StageStatus.Warn => 1, StageStatus.Pass => 2, StageStatus.Info => 3, _ => 4 };
		private static int CheckRank(PvtStatus s) => s switch { PvtStatus.Fail => 0, PvtStatus.Warn => 1, PvtStatus.Pass => 2, _ => 3 };
		private static bool HasCheckDetails(PvtCheck c) => c.Status is PvtStatus.Fail or PvtStatus.Warn;

		// The block heading row of a sorted table: "FAILED — CONTACT", "WARNINGS", "PASSED", ...
		private static string BlockTitle(int rank, string name, string runInterface, bool checks)
		{
			if (rank == 0) return "FAILED — " + (IfaceRank(name, runInterface) == 1 ? "CONTACTLESS" : "CONTACT");
			return rank switch { 1 => checks ? "OBSERVATIONS" : "WARNINGS", 2 => "PASSED", _ => checks ? "NOT APPLICABLE" : "INFORMATIONAL AND NOT RUN" };
		}

		private static string BlockRow(string title, int count, string? shade, string color, string width = "9600") =>
			$"<w:tr><w:tc><w:tcPr><w:tcW w:w=\"{width}\" w:type=\"dxa\"/><w:gridSpan w:val=\"4\"/><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{shade ?? "F2F2F2"}\"/></w:tcPr>{Para($"{title} ({count})", "Normal", color, bold: true)}</w:tc></w:tr>";

		// What the run was, in the operator's words.
		public static string ReportKind(CardReadResult r, LiveTransactionResult? txn)
		{
			var parts = new List<string>();
			if (txn != null) parts.Add(txn.OdaOnly ? "Offline data authentication" : "EMV transaction");
			if (r.OfflineTests.Any(t => !CvvTests.IsCvvTest(t.Id))) parts.Add("offline cryptography tests");
			if (r.OfflineTests.Any(t => CvvTests.IsCvvTest(t.Id))) parts.Add("CVV / CVC tests");
			if (parts.Count == 0) return "Card read";
			string s = string.Join(" + ", parts);
			return char.ToUpperInvariant(s[0]) + s.Substring(1);
		}

		// One row per test case the run performed, per interface: the card read
		// or transaction, the validation checks, then each offline / CVV test.
		private static string TestCasesTable(CardReadResult r, LiveTransactionResult? txn, IReadOnlyList<StageResult> stages)
		{
			static string[] Parts(string name) => name.Split(" · ");
			static bool IsIface(string s) => s is "Contact" or "Contactless";
			var ifaces = stages.Select(s => Parts(s.Name)[0]).Where(IsIface).Distinct().OrderBy(x => x == "Contactless" ? 1 : 0).ToList();
			if (ifaces.Count == 0) ifaces.Add(r.Interface == "contactless" ? "Contactless" : "Contact");
			bool two = stages.Any(s => IsIface(Parts(s.Name)[0]));
			var rows = new List<(string Case, string Iface, string Verdict, StageStatus Status, string Result)>();
			string V(StageStatus s) => s switch { StageStatus.Fail => "FAIL", StageStatus.NotRun => "N/A", _ => "PASS" };
			foreach (var iface in ifaces)
			{
				// The run's own steps: not under a test name.
				var own = stages.Where(s =>
				{
					var p = Parts(s.Name);
					if (two && p[0] != iface) return false;
					string first = two ? (p.Length > 1 ? p[1] : "") : p[0];
					return !(p.Length > (two ? 2 : 1) && OfflineTests.IsTestName(first));
				}).ToList();
				if (own.Count > 0 && (txn != null || r.OfflineTests.Count == 0))
				{
					var done = own.Where(s => s.Status != StageStatus.NotRun).Select(s => two ? string.Join(" · ", Parts(s.Name).Skip(1)) : s.Name).ToList();
					var st = own.Any(s => s.Status == StageStatus.Fail) ? StageStatus.Fail : StageStatus.Pass;
					string kind = txn == null ? "Card read" : txn.OdaOnly ? "Offline data authentication" : "EMV transaction";
					rows.Add((kind, iface, V(st), st, string.Join(" → ", done)));
				}
				var checks = r.Checks.Where(c => !two || c.Group.StartsWith(iface + " ·", StringComparison.Ordinal) || iface == "Contact" && !c.Group.StartsWith("Contact")).ToList();
				if (checks.Count > 0)
				{
					int f = checks.Count(c => c.Status == PvtStatus.Fail), w = checks.Count(c => c.Status == PvtStatus.Warn), p = checks.Count(c => c.Status == PvtStatus.Pass), na = checks.Count(c => c.Status == PvtStatus.NotApplicable);
					var st = f > 0 ? StageStatus.Fail : StageStatus.Pass;
					rows.Add(($"Validation checks ({checks.Count})", iface, V(st), st, $"{f} failed, {w} observations, {p} passed, {na} not applicable" + (f > 0 ? ": " + string.Join(", ", checks.Where(c => c.Status == PvtStatus.Fail).Select(c => c.Id)) : "")));
				}
				foreach (var t in r.OfflineTests.Where(t => (t.Interface == "contactless" ? "Contactless" : "Contact") == iface))
					rows.Add((t.Name + (CvvTests.IsCvvTest(t.Id) ? "" : " test"), iface, t.Status switch { StageStatus.Pass => "PASS", StageStatus.Fail => "FAIL", StageStatus.Warn => "NOT VERIFIED", _ => "N/A" }, t.Status, t.Summary));
			}
			var sb = new StringBuilder($"<w:tbl><w:tblPr><w:tblW w:w=\"9600\" w:type=\"dxa\"/>{TableBorders}<w:tblCellMar><w:left w:w=\"100\" w:type=\"dxa\"/><w:right w:w=\"100\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid><w:gridCol w:w=\"450\"/><w:gridCol w:w=\"2350\"/><w:gridCol w:w=\"1200\"/><w:gridCol w:w=\"1100\"/><w:gridCol w:w=\"4500\"/></w:tblGrid>");
			sb.Append("<w:tr><w:trPr><w:tblHeader/></w:trPr>")
			  .Append(Cell(Para("#", "Normal", bold: true), "E7E6E6", "450"))
			  .Append(Cell(Para("Test case", "Normal", bold: true), "E7E6E6", "2350"))
			  .Append(Cell(Para("Interface", "Normal", bold: true), "E7E6E6", "1200"))
			  .Append(Cell(Para("Verdict", "Normal", bold: true), "E7E6E6", "1100"))
			  .Append(Cell(Para("What was done / result", "Normal", bold: true), "E7E6E6", "4500"))
			  .Append("</w:tr>");
			for (int i = 0; i < rows.Count; i++)
			{
				var x = rows[i];
				sb.Append("<w:tr>")
				  .Append(Cell(Para((i + 1).ToString(), "Normal"), null, "450"))
				  .Append(Cell(Para(x.Case, "Normal", bold: true), null, "2350"))
				  .Append(Cell(Para(x.Iface, "Normal"), null, "1200"))
				  .Append(Cell(Para(x.Verdict, "Normal", StatusColor(x.Status), bold: true), StatusShade(x.Status), "1100"))
				  .Append(Cell(Para(x.Result, "Normal", x.Status == StageStatus.Fail ? StatusColor(x.Status) : null), null, "4500"))
				  .Append("</w:tr>");
			}
			return sb.Append("</w:tbl>").Append(Para("", "Normal")).ToString();
		}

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

		private static string ResultsTable(IReadOnlyList<StageResult> stages, string runInterface)
		{
			var sb = new StringBuilder($"<w:p><w:bookmarkStart w:id=\"9000\" w:name=\"results\"/><w:bookmarkEnd w:id=\"9000\"/></w:p><w:tbl><w:tblPr><w:tblW w:w=\"9600\" w:type=\"dxa\"/>{TableBorders}<w:tblCellMar><w:left w:w=\"100\" w:type=\"dxa\"/><w:right w:w=\"100\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid><w:gridCol w:w=\"500\"/><w:gridCol w:w=\"2900\"/><w:gridCol w:w=\"1100\"/><w:gridCol w:w=\"5100\"/></w:tblGrid>");
			sb.Append("<w:tr><w:trPr><w:tblHeader/></w:trPr>")
			  .Append(Cell(Para("#", "Normal", bold: true), "E7E6E6", "500"))
			  .Append(Cell(Para("Stage", "Normal", bold: true), "E7E6E6", "2900"))
			  .Append(Cell(Para("Status", "Normal", bold: true), "E7E6E6", "1100"))
			  .Append(Cell(Para("Result", "Normal", bold: true), "E7E6E6", "5100"))
			  .Append("</w:tr>");
			string? block = null;
			for (int i = 0; i < stages.Count; i++)
			{
				var s = stages[i];
				string title = BlockTitle(StageRank(s.Status), s.Name, runInterface, checks: false);
				if (title != block)
				{
					block = title;
					int n = stages.Count(x => BlockTitle(StageRank(x.Status), x.Name, runInterface, false) == title);
					sb.Append(BlockRow(title, n, StatusShade(s.Status), StatusColor(s.Status)));
				}
				sb.Append("<w:tr>")
				  .Append(Cell(Para((i + 1).ToString(), "Normal"), null, "500"))
				  .Append(Cell($"<w:p>{Link($"stage{i + 1}", s.Name)}</w:p>", null, "2900"))
				  .Append(Cell(Para(StatusText(s.Status), "Normal", StatusColor(s.Status), bold: true), StatusShade(s.Status), "1100"))
				  .Append(Cell($"<w:p>{Run(s.Summary + "    ")}{Link($"stage{i + 1}", "details")}</w:p>", null, "5100"))
				  .Append("</w:tr>");
			}
			return sb.Append("</w:tbl>").Append(Para("", "Normal")).ToString();
		}

		private static string ChecksTable(IReadOnlyList<PvtCheck> checks, string runInterface)
		{
			var sb = new StringBuilder($"<w:p><w:bookmarkStart w:id=\"9001\" w:name=\"checks\"/><w:bookmarkEnd w:id=\"9001\"/></w:p><w:tbl><w:tblPr><w:tblW w:w=\"9600\" w:type=\"dxa\"/>{TableBorders}<w:tblCellMar><w:left w:w=\"100\" w:type=\"dxa\"/><w:right w:w=\"100\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid><w:gridCol w:w=\"650\"/><w:gridCol w:w=\"2450\"/><w:gridCol w:w=\"1300\"/><w:gridCol w:w=\"5200\"/></w:tblGrid>");
			sb.Append("<w:tr><w:trPr><w:tblHeader/></w:trPr>")
			  .Append(Cell(Para("#", "Normal", bold: true), "E7E6E6", "650"))
			  .Append(Cell(Para("Check", "Normal", bold: true), "E7E6E6", "2450"))
			  .Append(Cell(Para("Status", "Normal", bold: true), "E7E6E6", "1300"))
			  .Append(Cell(Para("Result", "Normal", bold: true), "E7E6E6", "5200"))
			  .Append("</w:tr>");
			string? block = null;
			for (int i = 0; i < checks.Count; i++)
			{
				var c = checks[i];
				var st = CheckStage(c.Status);
				string grey = c.Status == PvtStatus.NotApplicable ? "7A7A7A" : "000000";
				string title = BlockTitle(CheckRank(c.Status), c.Group, runInterface, checks: true);
				if (title != block)
				{
					block = title;
					int n = checks.Count(x => BlockTitle(CheckRank(x.Status), x.Group, runInterface, true) == title);
					sb.Append(BlockRow(title, n, StatusShade(st), c.Status == PvtStatus.NotApplicable ? grey : StatusColor(st)));
				}
				bool details = HasCheckDetails(c);
				// The check's group (interface and area) in small grey under its id.
				string idCell = (details ? $"<w:p>{Link($"check{i + 1}", c.Id)}</w:p>" : Para(c.Id, "Normal", grey == "7A7A7A" ? grey : null))
					+ (c.Group.Length > 0 ? $"<w:p><w:pPr><w:spacing w:after=\"0\"/></w:pPr>{Run(c.Group, "7A7A7A", size: "16")}</w:p>" : "");
				sb.Append("<w:tr>")
				  .Append(Cell(Para((i + 1).ToString(), "Normal", grey), null, "650"))
				  .Append(Cell(idCell, null, "2450"))
				  .Append(Cell(Para(CheckText(c.Status), "Normal", c.Status == PvtStatus.NotApplicable ? grey : StatusColor(st), bold: c.Status != PvtStatus.NotApplicable), StatusShade(st), "1300"))
				  .Append(Cell(details ? $"<w:p>{Run(Plain(c.Summary) + "    ", StatusColor(st))}{Link($"check{i + 1}", "details")}</w:p>" : Para(Plain(c.Summary), "Normal", grey == "7A7A7A" ? grey : null), null, "5200"))
				  .Append("</w:tr>");
			}
			return sb.Append("</w:tbl>").Append(Para("", "Normal")).ToString();
		}

		private static string OfflineTestsTable(IReadOnlyList<OfflineTestResult> tests)
		{
			var sb = new StringBuilder($"<w:tbl><w:tblPr><w:tblW w:w=\"9600\" w:type=\"dxa\"/>{TableBorders}<w:tblCellMar><w:left w:w=\"100\" w:type=\"dxa\"/><w:right w:w=\"100\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid><w:gridCol w:w=\"500\"/><w:gridCol w:w=\"2200\"/><w:gridCol w:w=\"1300\"/><w:gridCol w:w=\"5600\"/></w:tblGrid>");
			sb.Append("<w:tr><w:trPr><w:tblHeader/></w:trPr>")
			  .Append(Cell(Para("#", "Normal", bold: true), "E7E6E6", "500"))
			  .Append(Cell(Para("Test", "Normal", bold: true), "E7E6E6", "2200"))
			  .Append(Cell(Para("Verdict", "Normal", bold: true), "E7E6E6", "1300"))
			  .Append(Cell(Para("Result", "Normal", bold: true), "E7E6E6", "5600"))
			  .Append("</w:tr>");
			for (int i = 0; i < tests.Count; i++)
			{
				var t = tests[i];
				string verdict = t.Status switch { StageStatus.Pass => "PASS", StageStatus.Fail => "FAIL", StageStatus.Warn => "NOT VERIFIED", _ => "N/A" };
				sb.Append("<w:tr>")
				  .Append(Cell(Para((i + 1).ToString(), "Normal"), null, "500"))
				  .Append(Cell(Para(t.Label, "Normal", bold: true), null, "2200"))
				  .Append(Cell(Para(verdict, "Normal", StatusColor(t.Status), bold: true), StatusShade(t.Status), "1300"))
				  .Append(Cell(Para(t.Summary, "Normal", t.Status == StageStatus.Fail ? StatusColor(t.Status) : null), null, "5600"))
				  .Append("</w:tr>");
			}
			return sb.Append("</w:tbl>").Append(Para("", "Normal")).ToString();
		}

		private static string Plain(string line) => line.Length > 2 && line[1] == ' ' && line[0] is '✔' or '✘' or '!' or '•' ? line.Substring(2) : line;

		// PAN shown in groups of four: 4761 3400 XXXX 0019.
		public static string Chunk4(string s) => s.Length <= 4 || s == "—" ? s : string.Join(" ", Enumerable.Range(0, (s.Length + 3) / 4).Select(i => s.Substring(i * 4, Math.Min(4, s.Length - i * 4))));
		// 0784 → "0784 (United Arab Emirates)", "0784 (AED, UAE Dirham)", 000000000100 → "000000000100 (AED 1.00)".
		public static string CountryText(string code) { var iso = code.Length == 4 && code.All(char.IsDigit) ? IsoCodesDictionary.FindByNumeric(code.Substring(1)) : null; return iso is { Country.Length: > 0 } ? $"{code} ({iso.Country})" : code; }
		public static string CurrencyText(string code) { var iso = code.Length == 4 && code.All(char.IsDigit) ? IsoCodesDictionary.FindByNumeric(code.Substring(1)) : null; return iso is { Currency.Length: > 0 } ? $"{code} ({iso.Currency}{(iso.CurrencyName.Length > 0 ? ", " + iso.CurrencyName : "")})" : code; }
		public static string AmountText(string amount, string currency)
		{
			if (amount.Length != 12 || !amount.All(char.IsDigit)) return amount;
			var iso = currency.Length == 4 && currency.All(char.IsDigit) ? IsoCodesDictionary.FindByNumeric(currency.Substring(1)) : null;
			decimal value = long.Parse(amount) / 100m;   // EMV amounts carry two implied decimals for the common currencies
			return $"{amount} ({(iso is { Currency.Length: > 0 } ? iso.Currency + " " : "")}{value:0.00})";
		}
		private static string InterfaceText(string i) => i switch { "contact" => "Contact (ISO 7816)", "contactless" => "Contactless (ISO 14443)", _ => i };
		private static string UserName() { try { return Environment.UserName; } catch { return "—"; } }
		private static string MachineName() { try { return Environment.MachineName; } catch { return "—"; } }

		// The APDU lines of a stage, written out as what was sent to the card
		// and what came back, so the reader does not have to know the > < marks.
		private static string Evidence(IReadOnlyList<string> lines)
		{
			var sb = new StringBuilder();
			for (int i = 0; i < lines.Count; i++)
			{
				string line = lines[i];
				if (line.StartsWith("> "))
				{
					string name = line.Substring(2).Trim();
					string? apdu = i + 1 < lines.Count && lines[i + 1].StartsWith("  ") && HexUtil.IsHex(lines[i + 1].Trim()) ? lines[i + 1].Trim() : null;
					sb.Append(Para("Sent to card: " + name + (apdu != null ? " — " + ApduParts(apdu) : ""), "Normal", bold: true));
					if (apdu != null) { sb.Append(Mono("→ " + apdu)); i++; }
				}
				else if (line.StartsWith("< "))
				{
					string rest = line.Substring(2).Trim();
					string sw = "", data = rest, note = "";
					int paren = rest.IndexOf("  (", StringComparison.Ordinal);
					if (paren > 0) { note = rest.Substring(paren + 3).TrimEnd(')'); rest = rest.Substring(0, paren).Trim(); }
					int sp = rest.LastIndexOf(' ');
					if (sp > 0) { sw = rest.Substring(sp + 1); data = rest.Substring(0, sp); } else if (rest.Length == 4) { sw = rest; data = ""; }
					sb.Append(Para($"Received from card: {(data.Length > 0 ? data.Length / 2 + " bytes of data, " : "no data, ")}status word {sw}{(sw.Length == 4 ? " (" + (note.Length > 0 ? note : EmvCardReader.SwText(sw)) + ")" : "")}", "Normal", sw.Length == 4 && sw != "9000" && !sw.StartsWith("61") ? StatusColor(StageStatus.Warn) : null, bold: true));
					if (data.Length > 0) sb.Append(Mono("← " + data));
				}
				else sb.Append(Mono(line));
			}
			return sb.ToString();
		}

		private static string ApduParts(string apdu)
		{
			if (apdu.Length < 8) return "";
			string cla = apdu.Substring(0, 2), ins = apdu.Substring(2, 2), p1 = apdu.Substring(4, 2), p2 = apdu.Substring(6, 2);
			string insName = ins switch { "A4" => "SELECT", "A8" => "GET PROCESSING OPTIONS", "B2" => "READ RECORD", "CA" => "GET DATA", "88" => "INTERNAL AUTHENTICATE", "20" => "VERIFY", "84" => "GET CHALLENGE", "AE" => "GENERATE AC", "82" => "EXTERNAL AUTHENTICATE", "24" => "PIN CHANGE/UNBLOCK", "18" => "APPLICATION UNBLOCK", "1E" => "APPLICATION BLOCK", "16" => "CARD BLOCK", "C0" => "GET RESPONSE", _ => "proprietary" };
			string body = apdu.Substring(8);
			string lc = "", data = "", le = "";
			if (body.Length >= 2)
			{
				int n = Convert.ToInt32(body.Substring(0, 2), 16);
				if (body.Length >= 2 + n * 2) { lc = body.Substring(0, 2); data = body.Substring(2, n * 2); le = body.Substring(2 + n * 2); }
				else le = body;
			}
			return $"CLA {cla}, INS {ins} ({insName}), P1 {p1}, P2 {p2}" + (lc.Length > 0 ? $", Lc {lc} ({Convert.ToInt32(lc, 16)} bytes of data)" : "") + (le.Length > 0 ? $", Le {le}" : "");
		}

		// What to do about a failed or warning stage, in the operator's terms.
		public static string StageRemedy(StageResult s)
		{
			string key = s.Name.Split(" (")[0].Split(" with ")[0];
			string sum = s.Summary;
			return key switch
			{
				"Application selection" => "The application could not be selected or the directory is inconsistent: check the PSE / PPSE directory entries and that the AID in 4F is selectable with SELECT by name. If the card has no directory, select the AID explicitly from the Application dropdown.",
				"Transaction log" => "The log entry (9F4D) points at a log the card does not return, or the log format (9F4F) is missing: make 9F4D, 9F4F and the log records consistent, or remove 9F4D.",
				"GPO and records" => "GET PROCESSING OPTIONS or a READ RECORD failed: check the PDOL (9F38) and the terminal data that fills it, and that every record the AFL (94) lists exists with the record range given.",
				"Cardholder data" => "Correct the cardholder data in the personalisation file: the PAN (5A) must pass the Luhn check and equal the track 2 PAN, the expiry (5F24) must be a real date in the future and equal track 2, and the name (5F20) must be SURNAME/FIRST NAME with the / separator.",
				"Processing restrictions" => "A TVR bit was set here: align the application version (9F08) with the terminal's, the Application Usage Control (9F07) with the transaction type and country, and the dates (5F24, 5F25); or adjust the terminal data if the terminal is the odd one out.",
				"Offline data authentication" => sum.Contains("CA key", StringComparison.OrdinalIgnoreCase) ? "Load the scheme CA public key for this RID and index (8F) under CA keys, then read the card again. Without it the certificates, DDA and CDA cannot be verified." : "A certificate did not verify: re-issue the issuer certificate from the scheme CA (90, 92, 9F32) and the ICC certificate from the issuer key over the exact signed records (9F46, 9F47, 9F48), and check 8F names the CA key actually used.",
				"Dynamic data authentication" => "INTERNAL AUTHENTICATE did not verify: the ICC private key on the card does not match the certified public key, or the DDOL (9F49) differs from what was signed. Personalise the ICC key pair and certificate together; if the card does not support DDA, clear the DDA bit in the AIP.",
				"Terminal risk management" => "Informational: the floor limit, velocity limits (9F14, 9F23) or new-card rule set a TVR bit. Change the terminal data (FLOOR line) or the card's limits if the outcome is not the one expected.",
				"Terminal action analysis" => "Informational: the request (AAC / ARQC / TC) follows the TVR against IAC (card) and TAC (terminal). Adjust TAC_DENIAL / TAC_ONLINE / TAC_DEFAULT in the terminal data or the card's IACs to get another decision.",
				"Cardholder verification" => sum.Contains("No CVM list", StringComparison.OrdinalIgnoreCase) ? "Add a CVM list (8E) to the card, or clear AIP byte 1 bit 5 if cardholder verification is not supported." : "The PIN was not accepted or no rule applied: check the CVM list (8E) rules and conditions, the PIN typed, the PIN try counter (9F17), and for enciphered PIN the PIN encipherment certificate (9F2D) or ICC key.",
				"First GENERATE AC" => sum.Contains("AAC", StringComparison.OrdinalIgnoreCase) ? "The card declined offline: compare the CVR / IAD with the card's risk parameters (offline counters and limits, PIN try counter, script counters) and the IACs. Reset the counters with a script or an online transaction if the card is simply exhausted." : sum.Contains("CDA", StringComparison.OrdinalIgnoreCase) && sum.Contains("FAIL") ? "CDA failed: the ICC key pair and certificate do not match, or the transaction data hash differs (PDOL / CDOL1 contents). Personalise key pair and certificate together." : sum.Contains("ATC", StringComparison.OrdinalIgnoreCase) ? "The ATC did not behave: the card's ATC must increase by one on every GENERATE AC and be at least the value GET DATA returned. A card that does not advance its ATC is faulty." : "The card refused GENERATE AC: check the CDOL1 (8C) and the data that fills it, and the card's state (blocked application, PIN tries).",
				"Cryptogram validation" => "The cryptogram does not verify: use the issuer's IMK-AC for this BIN, check the PAN / PSN the keys were derived from, and the cryptogram version (CVN in the IAD 9F10) the card uses. Every known method was tried; if none matches, the card's UDK-AC was personalised from another key.",
				"Issuer authentication" => sum.Contains("No path", StringComparison.OrdinalIgnoreCase) ? "The card neither supports EXTERNAL AUTHENTICATE (AIP byte 1 bit 3) nor carries tag 91 in CDOL2: add 91 0A to CDOL2 or enable EXTERNAL AUTHENTICATE in the card profile so the issuer response can reach the card." : "The card rejected the ARPC: choose the ARPC method the card expects (method 1 with ARC, method 2 with CSU, or the M/Chip response code), and make sure the IMK-AC and session key are right. A wrong ARPC also makes the second GENERATE AC return an AAC.",
				"Second GENERATE AC" => sum.Contains("NOT verified", StringComparison.OrdinalIgnoreCase) ? "The TC does not verify with the host keys: same remedy as the cryptogram validation (IMK-AC, PAN / PSN, CVN)." : "The card returned an AAC after issuer authentication: the ARPC was not accepted (wrong method, ARC / CSU or key) or the card's own rules declined (CIAC, counters). Check the CVR in the IAD (9F10) of this response for the reason bits.",
				"Issuer script" => "The script was refused: use the IMK-SMI of this BIN, the session key derivation the card expects (EMV CSK or M/Chip SKD), the right MAC length, and for PIN scripts the IMK-SMC for the PIN block. Check the status word: 6982 / 6988 is a MAC or secure-messaging failure, 6985 a state problem.",
				_ => "Review the commands and the card's status words above, correct the personalisation data concerned, and run the step again."
			};
		}
		private static StageStatus CheckStage(PvtStatus s) => s switch { PvtStatus.Pass => StageStatus.Pass, PvtStatus.Fail => StageStatus.Fail, PvtStatus.Warn => StageStatus.Warn, _ => StageStatus.NotRun };
		private static string CheckText(PvtStatus s) => s switch { PvtStatus.Pass => "PASS", PvtStatus.Fail => "FAIL", PvtStatus.Warn => "OBSERVATION", _ => "N/A" };

		// PASS or FAIL, nothing else: one failed stage fails the report even if
		// the transaction itself was approved afterwards.
		// PASS or FAIL and nothing else: the reasons live in the results and details.
		private static string VerdictBox(StageStatus status)
		{
			bool fail = status == StageStatus.Fail;
			string headline = fail ? "FAIL" : "PASS";
			return $"<w:tbl><w:tblPr><w:tblW w:w=\"9600\" w:type=\"dxa\"/>{TableBorders}<w:tblCellMar><w:top w:w=\"120\" w:type=\"dxa\"/><w:left w:w=\"160\" w:type=\"dxa\"/><w:bottom w:w=\"120\" w:type=\"dxa\"/><w:right w:w=\"160\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid><w:gridCol w:w=\"9600\"/></w:tblGrid><w:tr>"
				 + Cell($"<w:p><w:pPr><w:spacing w:before=\"0\" w:after=\"0\"/></w:pPr>{Run(headline, fail ? StatusColor(StageStatus.Fail) : "000000", bold: true, size: "36")}</w:p>", fail ? StatusShade(StageStatus.Fail) : null, "9600") + "</w:tr></w:tbl>" + Para("", "Normal");
		}

		// The one-word verdict used in the report and its file name.
		// Nothing read (no application, no stage run) is never a PASS.
		public static string Verdict(CardReadResult r) => r.Aid.Length == 0 || r.Stages.Count == 0
			|| r.Stages.Any(s => s.Status == StageStatus.Fail) || r.Checks.Any(c => c.Status == PvtStatus.Fail)
			|| r.OfflineTests.Any(t => t.Status == StageStatus.Fail) ? "FAIL" : "PASS";

		private static StageStatus VerdictStatus(CardReadResult r, LiveTransactionResult? txn)
		{
			return Verdict(r) == "FAIL" ? StageStatus.Fail : StageStatus.Pass;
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
			"<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Cambria\" w:hAnsi=\"Cambria\" w:cs=\"Cambria\"/><w:noProof/><w:sz w:val=\"20\"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after=\"40\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>" +
			"<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"60\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"44\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Subtitle\"><w:name w:val=\"Subtitle\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"360\"/></w:pPr><w:rPr><w:sz w:val=\"22\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"240\" w:after=\"80\"/><w:outlineLvl w:val=\"0\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"28\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Heading2\"><w:name w:val=\"heading 2\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"160\" w:after=\"40\"/><w:outlineLvl w:val=\"1\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"22\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Heading3\"><w:name w:val=\"heading 3\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"60\" w:after=\"20\"/><w:outlineLvl w:val=\"2\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"20\"/></w:rPr></w:style>" +
			"<w:style w:type=\"paragraph\" w:styleId=\"Code\"><w:name w:val=\"Code\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F5F7FA\"/><w:spacing w:after=\"0\" w:line=\"228\" w:lineRule=\"auto\"/></w:pPr><w:rPr><w:sz w:val=\"16\"/></w:rPr></w:style>" +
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
