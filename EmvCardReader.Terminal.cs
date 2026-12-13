using System.Text;

namespace TLV_Parser
{
	// The terminal-side checks of EMV Book 3 §10 that a real terminal makes
	// between reading the card and the first GENERATE AC: processing
	// restrictions, cardholder verification, terminal risk management and
	// terminal action analysis. Each sets Terminal Verification Results bits
	// and reports as its own stage.
	public static partial class EmvCardReader
	{
		// ── TVR bit names (EMV Book 3 Annex C5) ───────────────────────────
		public const int Tvr1OdaNotPerformed = 0x80, Tvr1SdaFailed = 0x40, Tvr1IccDataMissing = 0x20, Tvr1ExceptionFile = 0x10, Tvr1DdaFailed = 0x08, Tvr1CdaFailed = 0x04;
		public const int Tvr2VersionDiffer = 0x80, Tvr2Expired = 0x40, Tvr2NotEffective = 0x20, Tvr2ServiceNotAllowed = 0x10, Tvr2NewCard = 0x08;
		public const int Tvr3CvmNotSuccessful = 0x80, Tvr3UnrecognisedCvm = 0x40, Tvr3PinTryLimit = 0x20, Tvr3PinPadAbsent = 0x10, Tvr3PinNotEntered = 0x08, Tvr3OnlinePin = 0x04;
		public const int Tvr4FloorLimit = 0x80, Tvr4LowerOffline = 0x40, Tvr4UpperOffline = 0x20, Tvr4RandomOnline = 0x10, Tvr4MerchantOnline = 0x08;
		public const int Tvr5DefaultTdol = 0x80, Tvr5IssuerAuthFailed = 0x40, Tvr5ScriptBefore = 0x20, Tvr5ScriptAfter = 0x10;

		private static readonly (int Byte, int Bit, string Name)[] TvrNames =
		{
			(1, 0x80, "Offline data authentication not performed"), (1, 0x40, "SDA failed"), (1, 0x20, "ICC data missing"), (1, 0x10, "Card on exception file"), (1, 0x08, "DDA failed"), (1, 0x04, "CDA failed"),
			(2, 0x80, "ICC and terminal application versions differ"), (2, 0x40, "Expired application"), (2, 0x20, "Application not yet effective"), (2, 0x10, "Requested service not allowed for card product"), (2, 0x08, "New card"),
			(3, 0x80, "Cardholder verification not successful"), (3, 0x40, "Unrecognised CVM"), (3, 0x20, "PIN try limit exceeded"), (3, 0x10, "PIN pad not present or not working"), (3, 0x08, "PIN not entered"), (3, 0x04, "Online PIN entered"),
			(4, 0x80, "Transaction exceeds floor limit"), (4, 0x40, "Lower consecutive offline limit exceeded"), (4, 0x20, "Upper consecutive offline limit exceeded"), (4, 0x10, "Selected randomly for online"), (4, 0x08, "Merchant forced online"),
			(5, 0x80, "Default TDOL used"), (5, 0x40, "Issuer authentication failed"), (5, 0x20, "Script processing failed before final GENERATE AC"), (5, 0x10, "Script processing failed after final GENERATE AC"),
		};

		public static void SetTvr(CardReadResult r, int byteNo, int bit)
		{
			var b = HexUtil.Bytes(r.Tvr.PadRight(10, '0'));
			b[byteNo - 1] |= (byte)bit;
			r.Tvr = HexUtil.Hex(b);
		}

		public static IEnumerable<string> TvrText(string tvr)
		{
			if (tvr.Length != 10) yield break;
			var b = HexUtil.Bytes(tvr);
			foreach (var (bt, bit, name) in TvrNames)
				if ((b[bt - 1] & bit) != 0) yield return name;
		}

		private static string Terminal(ReadOptions opt, string tag, string fallback) => opt.Terminal.TryGetValue(tag, out var v) ? v : fallback;

		// ── Processing restrictions (Book 3 §10.4) ────────────────────────
		private static void ProcessingRestrictions(CardReadResult r, ReadOptions opt)
		{
			var img = r.Image!;
			r.Section("PROCESSING RESTRICTIONS");
			var notes = new List<string>();
			bool fail = false, warn = false;

			// Mandatory data objects
			// CDOL1 / CDOL2 belong to GENERATE AC; an EMV-mode contactless card
			// (qVSDC and alike) completes in the GPO and has no GENERATE AC, so
			// they are not mandatory there.
			// A card that completed in the GPO with no AFL (qUICS / qVSDC online
			// only, no ODA requested) has no records to read: the AFL and the ODA
			// data are not mandatory then.
			bool genAc = r.GpoAc == null;
			bool gpoOnly = r.GpoAc != null && r.Afl.Length == 0;
			var mandatory = new List<string> { "5A", "5F24", "82" };
			if (!gpoOnly) mandatory.Add("94");
			if (genAc) mandatory.AddRange(new[] { "8C", "8D" });
			bool oda = !gpoOnly && r.Aip.Length == 4 && (Convert.ToInt32(r.Aip.Substring(0, 2), 16) & 0x61) != 0;
			if (gpoOnly) notes.Add("The card completed the transaction in the GPO response with no AFL: no records, so the AFL and ODA data are not required");
			if (oda) mandatory.AddRange(new[] { "8F", "90", "9F32" });
			bool contactlessIface = r.Interface == "contactless" || r.GpoAc != null;
			var missing = mandatory.Where(t => t is "82" or "94" ? (t == "82" ? r.Aip.Length == 0 : r.Afl.Length == 0)
				: t == "5A" ? img.PanDigits == null : t == "5F24" ? img.Expiry == null : img.First(t) == null).ToList();
			if (contactlessIface && (img.PanFromTrack2 || img.ExpiryFromTrack2)) notes.Add("PAN / expiry taken from track 2 equivalent data (57): no 5A / 5F24 in the contactless records, which the contactless kernels allow");
			if (missing.Count > 0) { SetTvr(r, 1, Tvr1IccDataMissing); fail = true; notes.Add($"Mandatory data missing: {string.Join(", ", missing)} → TVR ICC data missing"); }
			else notes.Add("Mandatory data objects present (5A, 5F24, 82, 94" + (genAc ? ", 8C, 8D" : "; no CDOLs needed: the transaction completes in the GPO") + (oda ? ", 8F, 90, 9F32" : "") + ")");

			// Application version
			string? cardVer = img.First("9F08");
			string termVer = Terminal(opt, "9F09", "0002");
			if (cardVer != null && !cardVer.Equals(termVer, StringComparison.OrdinalIgnoreCase))
			{
				SetTvr(r, 2, Tvr2VersionDiffer); warn = true;
				notes.Add($"Application version: card 9F08 {cardVer}, terminal 9F09 {termVer} → TVR versions differ");
			}
			else notes.Add($"Application version 9F08 {cardVer ?? "absent"}, terminal {termVer}{(cardVer == null ? "" : ": same")}");

			// Application usage control
			string? auc = img.First("9F07");
			string termType = Terminal(opt, "9F35", "22");
			string termCountry = opt.Country;
			string? issuerCountry = img.First("5F28");
			bool atm = termType is "14" or "15" or "16";
			bool domestic = issuerCountry == null || issuerCountry.Equals(termCountry, StringComparison.OrdinalIgnoreCase);
			if (auc is { Length: 4 })
			{
				int b1 = Convert.ToInt32(auc.Substring(0, 2), 16);
				var uses = new List<string>();
				if ((b1 & 0x80) != 0) uses.Add("domestic cash"); if ((b1 & 0x40) != 0) uses.Add("international cash");
				if ((b1 & 0x20) != 0) uses.Add("domestic goods"); if ((b1 & 0x10) != 0) uses.Add("international goods");
				if ((b1 & 0x08) != 0) uses.Add("domestic services"); if ((b1 & 0x04) != 0) uses.Add("international services");
				if ((b1 & 0x02) != 0) uses.Add("ATMs"); if ((b1 & 0x01) != 0) uses.Add("non-ATM terminals");
				notes.Add($"AUC 9F07 {auc}: {string.Join(", ", uses)}");
				bool allowed = atm ? (b1 & 0x02) != 0
					: (b1 & 0x01) != 0 && (domestic ? (b1 & (0x20 | 0x08)) != 0 : (b1 & (0x10 | 0x04)) != 0);
				notes.Add($"Terminal type {termType} ({(atm ? "ATM" : "non-ATM")}), {(domestic ? "domestic" : "international")} (terminal country {termCountry}, issuer country {issuerCountry ?? "unknown"}): {(allowed ? "allowed" : "NOT allowed")}");
				if (!allowed) { SetTvr(r, 2, Tvr2ServiceNotAllowed); warn = true; notes.Add("→ TVR requested service not allowed for card product"); }
			}
			else notes.Add("AUC 9F07 absent: no usage restriction");

			// Dates
			if (img.Expiry is { Length: 6 } exp && DateTime.TryParseExact("20" + exp, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var expDate) && expDate.Date < DateTime.Today)
			{ SetTvr(r, 2, Tvr2Expired); warn = true; notes.Add($"Expired on {expDate:yyyy-MM-dd} → TVR expired application"); }
			if (img.Effective is { Length: 6 } eff && DateTime.TryParseExact("20" + eff, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var effDate) && effDate.Date > DateTime.Today)
			{ SetTvr(r, 2, Tvr2NotEffective); warn = true; notes.Add($"Effective from {effDate:yyyy-MM-dd} → TVR application not yet effective"); }

			if (img.First("5F2D") is { } lang) notes.Add($"Language preference 5F2D: {Ascii(lang)}");
			r.Trace.AddRange(notes.Select(n => "  " + n));
			r.Stage("Processing restrictions", fail ? StageStatus.Fail : warn ? StageStatus.Warn : StageStatus.Pass,
				fail ? notes.First(n => n.StartsWith("Mandatory data missing")) : warn ? string.Join("; ", notes.Where(n => n.Contains("→ TVR")).Select(n => n.Replace(" → TVR", ": TVR"))) : "Mandatory data present, version, usage control and dates OK", "PROCESSING RESTRICTIONS");
		}

		// ── Terminal risk management (Book 3 §10.6) ───────────────────────
		private static void TerminalRiskManagement(CardReadResult r, ReadOptions opt)
		{
			var img = r.Image!;
			r.Section("TERMINAL RISK MANAGEMENT");
			var notes = new List<string>();

			long amount = long.TryParse(opt.Amount, out var a) ? a : 0, floor = long.TryParse(opt.FloorLimit, out var f) ? f : 0;
			if (amount > floor) { SetTvr(r, 4, Tvr4FloorLimit); notes.Add($"Amount {opt.Amount} exceeds floor limit {opt.FloorLimit} → TVR floor limit exceeded"); }
			else notes.Add($"Amount {opt.Amount} within floor limit {opt.FloorLimit}");

			string? atcHex = r.Data.TryGetValue("9F36", out var atc) ? atc : null;
			string? lastHex = r.Data.TryGetValue("9F13", out var last) ? last : null;
			string? lcol = img.First("9F14"), ucol = img.First("9F23");
			if (lastHex == "0000") { SetTvr(r, 2, Tvr2NewCard); notes.Add("Last online ATC register 9F13 = 0000 → TVR new card"); }
			if (lcol != null && ucol != null)
			{
				if (atcHex == null || lastHex == null)
				{
					SetTvr(r, 4, Tvr4LowerOffline); SetTvr(r, 4, Tvr4UpperOffline);
					notes.Add($"Velocity: limits 9F14 {lcol} / 9F23 {ucol} but ATC or last online ATC not readable → both offline limit bits set");
				}
				else
				{
					int n = Convert.ToInt32(atcHex, 16) - Convert.ToInt32(lastHex, 16), lo = Convert.ToInt32(lcol, 16), hi = Convert.ToInt32(ucol, 16);
					notes.Add($"Velocity: ATC {atcHex} − last online {lastHex} = {n} offline transactions, lower limit {lo}, upper limit {hi}");
					if (n > lo) { SetTvr(r, 4, Tvr4LowerOffline); notes.Add("→ TVR lower consecutive offline limit exceeded"); }
					if (n > hi) { SetTvr(r, 4, Tvr4UpperOffline); notes.Add("→ TVR upper consecutive offline limit exceeded"); }
				}
			}
			else notes.Add("Velocity checking: no 9F14 / 9F23 on the card, not performed");
			notes.Add("Random transaction selection and exception file: not applied by this tool");
			notes.Add($"TVR after terminal risk management: {r.Tvr}" + (TvrText(r.Tvr).Any() ? " = " + string.Join(", ", TvrText(r.Tvr)) : " (no bits)"));
			r.Trace.AddRange(notes.Select(n => "  " + n));
			var bits = TvrText(r.Tvr).ToList();
			r.Stage("Terminal risk management", StageStatus.Info, bits.Count == 0 ? "No TVR bits set: within floor limit, velocity OK" : "TVR: " + string.Join(", ", bits), "TERMINAL RISK MANAGEMENT");
		}

		// ── Terminal action analysis (Book 3 §10.7) ───────────────────────
		// Returns "AAC", "ARQC" or "TC" and records why.
		public static string TerminalActionAnalysis(CardReadResult r, ReadOptions opt, bool addStage = true)
		{
			var img = r.Image!;
			if (addStage) r.Section("TERMINAL ACTION ANALYSIS");
			string iacDen = img.First("9F0E") ?? "0000000000", iacOnl = img.First("9F0F") ?? "0000000000", iacDef = img.First("9F0D") ?? "0000000000";
			string tacDen = opt.TacDenial, tacOnl = opt.TacOnline, tacDef = opt.TacDefault;
			var tvr = HexUtil.Bytes(r.Tvr.PadRight(10, '0'));
			IEnumerable<string> Hits(string iac, string tac)
			{
				var i = HexUtil.Bytes(iac.PadRight(10, '0')); var t = HexUtil.Bytes(tac.PadRight(10, '0'));
				foreach (var (bt, bit, name) in TvrNames)
					if ((tvr[bt - 1] & bit) != 0 && ((i[bt - 1] | t[bt - 1]) & bit) != 0) yield return name;
			}
			var den = Hits(iacDen, tacDen).ToList(); var onl = Hits(iacOnl, tacOnl).ToList(); var def = Hits(iacDef, tacDef).ToList();
			string decision = den.Count > 0 ? "AAC" : onl.Count > 0 ? "ARQC" : "TC";
			r.DefaultDecision = def.Count > 0 ? "AAC" : "TC";
			var lines = new List<string>
			{
				$"TVR {r.Tvr}: {(TvrText(r.Tvr).Any() ? string.Join(", ", TvrText(r.Tvr)) : "no bits set")}",
				$"IAC-Denial 9F0E {iacDen} | TAC-Denial {tacDen}: {(den.Count > 0 ? string.Join(", ", den) : "no match")}",
				$"IAC-Online 9F0F {iacOnl} | TAC-Online {tacOnl}: {(onl.Count > 0 ? string.Join(", ", onl) : "no match")}",
				$"IAC-Default 9F0D {iacDef} | TAC-Default {tacDef}: {(def.Count > 0 ? string.Join(", ", def) + " (decline if unable to go online)" : "no match (approve offline if unable to go online)")}",
				$"Decision: request {decision} on the first GENERATE AC"
			};
			if (addStage)
			{
				r.Trace.AddRange(lines.Select(l => "  " + l));
				r.Stage("Terminal action analysis", StageStatus.Info,
					$"Request {decision}: " + (den.Count > 0 ? "denial on " + string.Join(", ", den) : onl.Count > 0 ? "online for " + string.Join(", ", onl) : "no TVR bit matches the action codes, approve offline"), "TERMINAL ACTION ANALYSIS");
			}
			return decision;
		}

		// ── Cardholder verification (Book 3 §10.5) ────────────────────────
		public sealed class CvmOutcome
		{
			public string Results = "3F0000";   // 9F34: method, condition, result
			public string Summary = "";
			public StageStatus Status = StageStatus.Info;
			public bool PinVerified;
		}

		public static CvmOutcome CardholderVerification(ICardTransport card, CardReadResult r, ReadOptions opt, string? offlinePin)
		{
			var img = r.Image!;
			r.Section("CARDHOLDER VERIFICATION");
			var o = new CvmOutcome();
			bool contactless = opt.Interface == ReadInterface.Contactless;   // only a pass known to be contactless
			if (contactless && opt.ContactlessCvmLimit is { Length: > 0 } lim && long.TryParse(lim, out long cvmLimit) && long.TryParse(opt.Amount, out long amt0) && amt0 <= cvmLimit)
			{
				r.Trace.Add($"  Contactless: amount {amt0} is within the reader CVM required limit {cvmLimit}: no CVM performed");
				o.Results = "3F0000"; o.Summary = $"Contactless: amount within the reader CVM required limit ({cvmLimit}), no CVM"; o.Status = StageStatus.Pass;
				return o;
			}
			string? list = img.First("8E");
			bool aipCvm = r.Aip.Length == 4 && (Convert.ToInt32(r.Aip.Substring(0, 2), 16) & 0x10) != 0;
			if (!aipCvm || list == null || list.Length < 20)
			{
				r.Trace.Add(!aipCvm ? "  AIP: cardholder verification not supported" : "  No CVM list (8E)");
				o.Summary = !aipCvm ? "Not supported by the AIP" : "No CVM list on the card";
				if (aipCvm) { SetTvr(r, 1, Tvr1IccDataMissing); o.Status = StageStatus.Warn; }
				return o;
			}
			long x = Convert.ToInt64(list.Substring(0, 8), 16), y = Convert.ToInt64(list.Substring(8, 8), 16);
			long amount = long.TryParse(opt.Amount, out var a) ? a : 0;
			bool sameCurrency = (img.First("9F42") ?? img.First("5F28") ?? opt.Currency).Equals(opt.Currency, StringComparison.OrdinalIgnoreCase);
			string termType = Terminal(opt, "9F35", "22");
			r.Trace.Add($"  CVM list 8E: X {x}, Y {y}, {(list.Length - 16) / 4} rule(s); amount {amount}, {(sameCurrency ? "same" : "different")} currency");

			for (int i = 16; i + 4 <= list.Length; i += 4)
			{
				int code = Convert.ToInt32(list.Substring(i, 2), 16), cond = Convert.ToInt32(list.Substring(i + 2, 2), 16);
				int method = code & 0x3F; bool next = (code & 0x40) != 0;
				bool condOk = cond switch
				{
					0x00 => true, 0x01 => false, 0x02 => true, 0x03 => true, 0x04 => false, 0x05 => false,
					0x06 => sameCurrency && amount < x, 0x07 => sameCurrency && amount >= x, 0x08 => sameCurrency && amount < y, 0x09 => sameCurrency && amount >= y,
					_ => false
				};
				string rule = $"rule {list.Substring(i, 4)} ({CvmName(method)}, {CvmCondition(cond)})";
				if (!condOk) { r.Trace.Add($"  {rule}: condition not met, next rule"); continue; }
				// A contactless reader has no contact PIN path to the card: offline PIN is not supported there.
				bool supported = contactless ? method is 0x00 or 0x02 or 0x1E or 0x1F : method is 0x00 or 0x01 or 0x02 or 0x03 or 0x04 or 0x05 or 0x1E or 0x1F;
				if (!supported)
				{
					r.Trace.Add($"  {rule}: method not recognised by this terminal" + (next ? ", next rule" : ", CVM fails"));
					SetTvr(r, 3, Tvr3UnrecognisedCvm);
					if (next) continue;
					SetTvr(r, 3, Tvr3CvmNotSuccessful); o.Results = $"{code:X2}{cond:X2}01"; o.Summary = $"{rule} not recognised, verification failed"; o.Status = StageStatus.Fail; return o;
				}
				r.Trace.Add($"  {rule}: applies");
				switch (method)
				{
					case 0x1F:
						o.Results = $"{code:X2}{cond:X2}02"; o.Summary = "No CVM required by the card's list"; o.Status = StageStatus.Pass; return o;
					case 0x1E:
						o.Results = $"{code:X2}{cond:X2}00"; o.Summary = "Signature (paper): result unknown until the receipt is signed"; o.Status = StageStatus.Info; return o;
					case 0x02:
						if (opt.AskOnlinePin != null)
						{
							r.Trace.Add("  Online PIN required: asking the cardholder on the PIN pad");
							string? online = opt.AskOnlinePin(r);
							if (string.IsNullOrEmpty(online))
							{
								// EMV Book 3, 10.5: PIN pad present but the PIN was not entered.
								SetTvr(r, 3, Tvr3PinNotEntered);
								r.Trace.Add("  Online PIN entry bypassed" + (next ? ", next rule" : ", CVM fails"));
								if (next) continue;
								SetTvr(r, 3, Tvr3CvmNotSuccessful);
								o.Results = $"{code:X2}{cond:X2}01"; o.Summary = "Online PIN required, entry bypassed → not successful"; o.Status = StageStatus.Warn; return o;
							}
							r.Trace.Add("  Online PIN entered (enciphered for the issuer; not shown)");
							SetTvr(r, 3, Tvr3OnlinePin);
							o.Results = $"{code:X2}{cond:X2}00"; o.Summary = "Online PIN entered: sent enciphered to the issuer in the authorisation"; o.Status = StageStatus.Info; return o;
						}
						SetTvr(r, 3, Tvr3OnlinePin);
						o.Results = $"{code:X2}{cond:X2}00"; o.Summary = "Online PIN: would be sent to the issuer in the authorisation"; o.Status = StageStatus.Info; return o;
					case 0x00:
						SetTvr(r, 3, Tvr3CvmNotSuccessful);
						o.Results = $"{code:X2}{cond:X2}01"; o.Summary = "Rule says fail CVM processing"; o.Status = StageStatus.Warn; return o;
					default:   // 01, 03 plaintext offline PIN; 04, 05 enciphered offline PIN (+ signature)
						bool enciphered = method is 0x04 or 0x05;
						// No PIN typed in the selection box: ask the operator now.
						bool prompted = false;
						if (string.IsNullOrEmpty(offlinePin) && opt.AskPin != null)
						{
							prompted = true;
							r.Trace.Add($"  Offline {(enciphered ? "enciphered" : "plaintext")} PIN required: asking the operator");
							offlinePin = opt.AskPin(enciphered, r.Data.TryGetValue("9F17", out var tries) ? tries : null) ?? "";
							r.Trace.Add(offlinePin.Length > 0 ? "  PIN entered by the operator (not shown)" : "  Operator skipped the PIN");
						}
						if (string.IsNullOrEmpty(offlinePin))
						{
							SetTvr(r, 3, Tvr3PinNotEntered); SetTvr(r, 3, Tvr3CvmNotSuccessful);
							r.Trace.Add("  Offline PIN required but none typed: PIN not entered");
							o.Results = $"{code:X2}{cond:X2}01"; o.Summary = $"Offline {(enciphered ? "enciphered" : "plaintext")} PIN required, none typed → not successful"; o.Status = StageStatus.Warn;
							return o;
						}
						string ptcBefore = r.Data.TryGetValue("9F17", out var p) ? p : "?";
						string block = "2" + offlinePin.Length.ToString("X1") + offlinePin.PadRight(14, 'F');
						string sw;
						if (!enciphered)
							(_, sw) = Send(card, r, "VERIFY (plaintext offline PIN)", "0020008008" + block);
						else
						{
							var key = PinEncipherKey(r);
							if (key == null) { r.Trace.Add("  No PIN encipherment key (9F2D) or ICC key recovered: enciphered PIN not possible"); SetTvr(r, 3, Tvr3CvmNotSuccessful); o.Results = $"{code:X2}{cond:X2}01"; o.Summary = "Enciphered PIN required but no key to encipher with"; o.Status = StageStatus.Fail; return o; }
							var (chal, swC) = Send(card, r, "GET CHALLENGE", "0084000008");
							if (swC != "9000" || chal.Length != 16) { SetTvr(r, 3, Tvr3CvmNotSuccessful); o.Results = $"{code:X2}{cond:X2}01"; o.Summary = $"GET CHALLENGE failed ({swC})"; o.Status = StageStatus.Fail; return o; }
							string enc = EmvCertificates.EncipherPin(key, block, chal);
							(_, sw) = Send(card, r, "VERIFY (enciphered offline PIN)", "0020008800" + (enc.Length / 2).ToString("X2") + enc);
						}
						string ptcAfter = "?";
						var (ptcResp, ptcSw) = Send(card, r, "GET DATA 9F17 (PIN try counter after VERIFY)", "80CA9F1700");
						if (ptcSw == "9000") { ptcAfter = Ber.Find(ptcResp, "9F17") ?? ptcResp; r.Data["9F17"] = ptcAfter; }
						if (sw == "9000")
						{
							if (prompted) opt.PinAccepted?.Invoke(offlinePin);
							o.PinVerified = true; o.Results = $"{code:X2}{cond:X2}02"; o.Status = StageStatus.Pass;
							o.Summary = $"Offline {(enciphered ? "enciphered" : "plaintext")} PIN verified (9000); PIN try counter {ptcBefore} → {ptcAfter}";
						}
						else
						{
							SetTvr(r, 3, Tvr3CvmNotSuccessful);
							if (sw == "6983" || sw == "63C0") SetTvr(r, 3, Tvr3PinTryLimit);
							o.Results = $"{code:X2}{cond:X2}01"; o.Status = StageStatus.Fail;
							o.Summary = sw.StartsWith("63C") ? $"Wrong PIN: {sw[3]} tries left (PIN try counter {ptcBefore} → {ptcAfter})" : sw == "6983" ? "PIN blocked (PIN try limit exceeded)" : $"VERIFY returned {sw} ({SwText(sw)})";
						}
						return o;
				}
			}
			r.Trace.Add("  No rule applies");
			SetTvr(r, 3, Tvr3CvmNotSuccessful);
			o.Results = "3F0001"; o.Summary = "No CVM rule applies to this transaction → not successful"; o.Status = StageStatus.Warn;
			return o;
		}

		// The key that enciphers an offline PIN: the ICC PIN encipherment key
		// (9F2D certificate under the issuer key) when the card has one, else
		// the ICC public key itself (Book 2 §7.1).
		private static RsaPublicKey? PinEncipherKey(CardReadResult r)
		{
			var img = r.Image!;
			if (img.First("9F2D") is { } cert && r.IssuerKey != null)
			{
				var c = EmvCertificates.VerifyIccCert(r.IssuerKey, cert, img.First("9F2F") ?? "", img.First("9F2E") ?? "03", "", img.PanDigits ?? "");
				r.Trace.Add($"  ICC PIN encipherment certificate 9F2D: {(c.Verified ? "VERIFIED" : "not verified, key still used")}");
				if (c.Key != null) return c.Key;
			}
			return r.IccKey;
		}

		private static string CvmName(int m) => m switch
		{
			0x00 => "fail CVM", 0x01 => "plaintext PIN by ICC", 0x02 => "online PIN", 0x03 => "plaintext PIN by ICC + signature",
			0x04 => "enciphered PIN by ICC", 0x05 => "enciphered PIN by ICC + signature", 0x1E => "signature", 0x1F => "no CVM", _ => $"method {m:X2}"
		};
		private static string CvmCondition(int c) => c switch
		{
			0x00 => "always", 0x01 => "if unattended cash", 0x02 => "if not cash/cashback", 0x03 => "if terminal supports the CVM", 0x04 => "if manual cash",
			0x05 => "if purchase with cashback", 0x06 => "if amount < X", 0x07 => "if amount ≥ X", 0x08 => "if amount < Y", 0x09 => "if amount ≥ Y", _ => $"condition {c:X2}"
		};

		// ── Dynamic data authentication (Book 2 §6.5) ─────────────────────
		// INTERNAL AUTHENTICATE with the DDOL, the signature recovered with the
		// ICC key. Used when the AIP offers DDA and CDA is not being run.
		public static bool DynamicDataAuthentication(ICardTransport card, CardReadResult r, ReadOptions opt)
		{
			var img = r.Image!;
			r.Section("DYNAMIC DATA AUTHENTICATION");
			if (r.IccKey == null) { r.Trace.Add("  ICC key not recovered: DDA not possible"); SetTvr(r, 1, Tvr1OdaNotPerformed); r.Stage("Dynamic data authentication", StageStatus.Warn, "ICC key not recovered (CA key missing or certificate failed)", "DYNAMIC DATA AUTHENTICATION"); return false; }
			string ddol = img.First("9F49") ?? "9F3704";
			string ddolData = FillDol(ddol, opt, r.Un, r, new Dictionary<string, string>());
			var (resp, sw) = Send(card, r, "INTERNAL AUTHENTICATE", "00880000" + (ddolData.Length / 2).ToString("X2") + ddolData + "00");
			r.InternalAuthRaw = resp;
			if (sw != "9000") { SetTvr(r, 1, Tvr1DdaFailed); r.Stage("Dynamic data authentication", StageStatus.Fail, $"INTERNAL AUTHENTICATE refused with {sw} ({SwText(sw)})", "DYNAMIC DATA AUTHENTICATION"); return false; }
			string sdad = resp.StartsWith("80", StringComparison.OrdinalIgnoreCase) ? Ber.Find(resp, "80") ?? "" : Ber.Find(Ber.Find(resp, "77") ?? "", "9F4B") ?? "";
			var check = EmvCertificates.VerifyDda(r.IccKey, sdad, ddolData);
			r.Trace.Add($"[Signed dynamic application data] {(check.Verified ? "VERIFIED" : "FAILED")}");
			r.Trace.AddRange(check.Lines.Select(l => "  " + l));
			r.Trace.AddRange(check.Problems.Select(p => "  ! " + p));
			if (!check.Verified) SetTvr(r, 1, Tvr1DdaFailed);
			r.Stage("Dynamic data authentication", check.Verified ? StageStatus.Pass : StageStatus.Fail,
				check.Verified ? $"DDA passed: signature over DDOL data {ddolData} recovered with the ICC key, ICC dynamic number {check.IccDynamicNumber}" : "DDA FAILED: " + string.Join(" ", check.Problems), "DYNAMIC DATA AUTHENTICATION");
			return check.Verified;
		}
	}
}
