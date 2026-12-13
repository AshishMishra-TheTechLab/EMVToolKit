using System.Security.Cryptography;
using System.Text;

namespace TLV_Parser
{
	public enum ReadInterface { Auto, Contact, Contactless }

	public sealed class ReadOptions
	{
		public ReadInterface Interface = ReadInterface.Auto;
		public string Amount = "000000000100", Country = "0784", Currency = "0784";
		public string Date = DateTime.Today.ToString("yyMMdd"), Time = DateTime.Now.ToString("HHmmss");
		public string? Un;                       // null: random per read
		public string Ttq = "B6004000";          // 9F66: MSD, qVSDC, EMV contact, online PIN, signature; the ODA bit is added only when offline data authentication is planned (see TtqWithOda)
		public string? PreferredAid;             // pick this AID when the directory lists several
		public Func<IReadOnlyList<CardApplication>, string?>? SelectApplication;   // null result cancels selection
		public bool GetData = true;              // GET DATA for ATC, last online ATC, PIN try counter, log format
		public bool ReadLog = true;              // follow 9F4D: GET DATA 9F4F and the log records
		// Online PIN rule applies: the terminal asks the cardholder (the card result so far is given,
		// so the host side can check the PIN); null or "" = PIN entry bypassed.
		public Func<CardReadResult, string?>? AskOnlinePin;
		public Func<bool, string?, string?>? AskPin;   // (enciphered, PIN try counter) → the PIN, or null to go on without one; asked when an offline PIN rule applies and none was typed
		public Action<string>? PinAccepted;      // called with a prompted PIN only after the card answered 9000 to VERIFY
		public bool FullRead;                    // Read Card: also every record of SFI 1-20 outside the AFL and every GET DATA object the scheme defines, for the full XEMV image
		public Dictionary<string, string> Terminal = new(StringComparer.OrdinalIgnoreCase);   // terminal data that beats the defaults (tag → hex)
		public Func<string, string, RsaPublicKey?>? CaLookup;   // (RID, CA index) → CA public key, for offline data authentication
		public Action<string>? OnSection;        // progress: called with each section title as the read proceeds
		public Action<string>? OnTrace;          // progress: called with every trace line (commands, responses, working) as it is written
		// Terminal risk parameters and action codes (EMV Book 3 §10.6, §10.7).
		// Contactless reader CVM required limit (n12): at or below it no CVM is
		// performed on a contactless transaction; null = not applied.
		public string? ContactlessCvmLimit;
		public string FloorLimit = "000000000000";   // zero: every amount goes online, as most test terminals are set
		public string TacDenial = "0010000000", TacOnline = "DC4004F800", TacDefault = "DC4000A800";
	}

	public sealed record CardApplication(string Aid, string Name);

	public enum StageStatus { Pass, Fail, Warn, Info, NotRun }

	// The APDU trace, with a hook so the progress window can show each line
	// under the step it belongs to while the run is still going.
	public sealed class TraceList : List<string>
	{
		public Action<string>? OnLine;
		public new void Add(string line) { base.Add(line); OnLine?.Invoke(line); }
		public new void AddRange(IEnumerable<string> lines) { foreach (var l in lines) Add(l); }
	}

	public sealed class StageResult
	{
		public string Name = "", Summary = "";
		public string Section = "";               // the trace section (progress step) the stage belongs to
		public StageStatus Status;
		public readonly List<string> Evidence = new();
	}

	public sealed class CardLogEntry
	{
		public int Record;
		public string Hex = "";
		public readonly List<(string Tag, string Value)> Fields = new();
	}

	public sealed class CardReadResult
	{
		public string Reader = "", Atr = "", Interface = "", Aid = "", Label = "";
		public string Fci = "";                  // inside 6F
		public string PdolData = "";             // what went into the GPO (for the CDA hash)
		public EmvCardReader.AcResponse? GpoAc;   // set when an EMV-mode contactless GPO already carried the cryptogram
		public Action<string>? OnSection;          // progress callback, one call per section
		public string Tvr = "0000000000";        // terminal verification results built up by the terminal-side stages
		public string TerminalDecision = "", DefaultDecision = "";   // ARQC / TC / AAC from terminal action analysis; what to do when unable to go online
		public string LogFormat = "";            // 9F4F
		public readonly List<CardLogEntry> Log = new();
		public RsaPublicKey? IssuerKey, IccKey;  // recovered by offline data authentication when a CA key was available
		public RsaPublicKey? CaKeyUsed;              // the CA public key the certificate chain was verified against
		public bool? OdaVerified;                // null: not attempted
		public readonly List<EmvCardReader.DataCheck> DataChecks = new();   // PAN / expiry / name points, each with a verdict
		public readonly List<string> OdaLines = new();

		// Section headers in the trace, remembered so a stage can show its own lines.
		public readonly List<(string Title, int Start)> Sections = new();
		public void Section(string title)
		{
			OnSection?.Invoke(title);
			Trace.Add("");
			Trace.Add($"──── {title} ────");
			Sections.Add((title, Trace.Count));
		}
		public List<string> SectionLines(string title)
		{
			int i = Sections.FindIndex(s => s.Title == title);
			if (i < 0) return new List<string>();
			int start = Sections[i].Start, end = i + 1 < Sections.Count ? Sections[i + 1].Start - 2 : Trace.Count;
			return Trace.GetRange(start, Math.Max(0, end - start)).ToList();
		}

		// One row per step of the read / transaction, the way a test tool
		// reports them, with a clear verdict each.
		public readonly List<StageResult> Stages = new();
		public StageResult Stage(string name, StageStatus status, string summary, string? sectionTitle = null)
		{
			var s = new StageResult { Name = name, Status = status, Summary = summary, Section = sectionTitle ?? "" };
			if (sectionTitle != null) s.Evidence.AddRange(SectionLines(sectionTitle));
			Stages.Add(s);
			return s;
		}
		public string Aip = "", Afl = "";
		// The AIP for this read: what the card returned to GET PROCESSING OPTIONS.
		// A personalisation image carries both interfaces (A005 contact, B005
		// contactless), so it only fills in when the card gave none.
		public string AipFor(CardImage? img) => Aip.Length == 4 ? Aip
			: (Interface == "contactless" ? img?.ContactlessAip ?? img?.Aip : img?.Aip) ?? "";
		public string GpoResponse = "";          // 82 + 94 (+ the rest of a 77 template)
		public string Un = "";                   // 9F37 used in the PDOL (and the CDOLs of a transaction)
		public readonly List<string> Aids = new();
		public readonly Dictionary<string, string> AidLabels = new(StringComparer.OrdinalIgnoreCase);   // AID → application label from the directory
		public readonly List<(int Sfi, int Rec, string Hex)> Records = new();
		public readonly Dictionary<string, string> Data = new();   // GET DATA results, tag → value
		// Raw responses kept for the validation checks (Fime PVT style): the
		// directory FCI, the directory records, the application FCI, the GPO,
		// every READ RECORD with its status word, every GET DATA response,
		// INTERNAL AUTHENTICATE and the first GENERATE AC.
		public string PseFciRaw = "", PpseFciRaw = "", AppFciRaw = "", GpoRaw = "", InternalAuthRaw = "", GenAcRaw = "", GenAcRequest = "";
		public readonly List<string> PseRecordsRaw = new();
		public readonly List<(int Sfi, int Rec, string Hex, string Sw)> RecordsRaw = new();
		public readonly Dictionary<string, string> GetDataRaw = new();
		public readonly List<PvtCheck> Checks = new();
		public readonly List<OfflineTestResult> OfflineTests = new();   // the offline cryptography tests of this run, one verdict each
		public readonly TraceList Trace = new();
		public readonly List<string> Warnings = new();
		public string Perso = "";                // the read image in XEMV DGI form (FCI, GPO, AFL records)
		public string FullPerso = "";            // with a full read: everything the card gave, as XEMV (adds the other records and GET DATA objects)
		public readonly List<(int Sfi, int Rec, string Hex)> ExtraRecords = new();   // records found outside the AFL by the full read
		public CardImage? Image;
	}

	// Walks an EMV card the way a terminal does, up to and including the
	// records, and turns what it read into the parser's XEMV format so the
	// other tabs can work on it. No GENERATE AC: nothing on the card changes.
	public static partial class EmvCardReader
	{
		public const string PpseName = "2PAY.SYS.DDF01", PseName = "1PAY.SYS.DDF01";

		public static CardReadResult Read(ICardTransport card, ReadOptions opt, TagCatalog? catalog = null)
		{
			var r = new CardReadResult { Reader = card.Name, Atr = card.Atr };
			r.OnSection = opt.OnSection;
			r.Trace.OnLine = opt.OnTrace;
			r.Section("RESET");
			r.Trace.Add($"Reader  {card.Name}");
			r.Trace.Add($"ATR     {card.Atr}");
			r.Trace.AddRange(AtrDecoder.Decode(card.Atr).Select(l => "  " + l));
			catalog ??= TagCatalog.Current;

			// 1. Directory: PPSE for contactless, PSE for contact, then the RIDs
			//    of the known schemes by partial selection.
			r.Section("APPLICATION SELECTION");
			string? hint = ReaderHint(card.Name) ?? AtrHint(card.Atr);
			var order = opt.Interface switch
			{
				ReadInterface.Contact => new[] { PseName, PpseName },
				ReadInterface.Contactless => new[] { PpseName, PseName },
				_ => hint == "contact" ? new[] { PseName, PpseName } : new[] { PpseName, PseName }
			};
			foreach (var name in order)
			{
				var (resp, sw) = Select(card, r, Encoding.ASCII.GetBytes(name), $"SELECT {name}");
				if (sw != "9000") continue;
				if (name == PpseName) r.PpseFciRaw = resp; else r.PseFciRaw = resp;
				// Contactless was chosen, but only the contact directory (PSE) answered
				// and the ATR is a contact card's own: the card is being read through
				// the contact interface (in the slot, or the reader's contact side).
				// Validating that as contactless would check the contact AIP, AFL and
				// records against the contactless rules.
				if (opt.Interface == ReadInterface.Contactless && name == PseName && AtrHint(card.Atr) == "contact")
					throw new CardReadException($"Contactless was chosen, but the card did not answer PPSE (2PAY.SYS.DDF01) and answered PSE with a contact ATR ({card.Atr}): it is being read through the contact interface, so contactless was not tested. Take the card out of the slot and tap it on the contactless antenna, or pick the reader's contactless (CL / PICC) slot.", r);
				r.Interface = InterfaceOf(opt.Interface, card.Name, card.Atr, name == PpseName);
				if (name == PpseName) ListPpse(resp, r);
				else ListPse(card, resp, r);
				if (r.Aids.Count > 0) break;
			}
			if (r.Aids.Count == 0)
			{
				r.Warnings.Add("No payment directory (PPSE/PSE) with applications; trying the AIDs and RIDs of every scheme (Visa, Mastercard, UnionPay, Jaywan, Himyan, Maal, CPACE and the user's own schemes).");
				TryCandidateAids(card, r, catalog);
			}
			if (r.Aids.Count == 0) throw new CardReadException("The card has no payment application this tool knows how to select.", r);
			if (r.Interface == "") r.Interface = opt.Interface == ReadInterface.Contact ? "contact" : opt.Interface == ReadInterface.Contactless ? "contactless" : ReaderHint(card.Name) ?? AtrHint(card.Atr) ?? "unknown";
			r.Trace.Add("Applications: " + string.Join(", ", r.Aids.Select(a => r.AidLabels.TryGetValue(a, out var l) && l.Length > 0 ? $"{a} ({l})" : a)));

			// 2. SELECT AID
			string? selected = opt.PreferredAid != null && r.Aids.Contains(opt.PreferredAid, StringComparer.OrdinalIgnoreCase)
				? opt.PreferredAid
				: r.Aids.Count > 1 && opt.SelectApplication != null
					? opt.SelectApplication(r.Aids.Select(a => new CardApplication(a, r.AidLabels.TryGetValue(a, out var name) ? name : "")).ToList())
					: r.Aids[0];
			if (selected == null) throw new CardReadException("Application selection was cancelled.", r);
			if (!r.Aids.Contains(selected, StringComparer.OrdinalIgnoreCase))
				throw new CardReadException($"The selected application {selected} is not in the card's application directory.", r);
			r.Aid = r.Aids.First(a => a.Equals(selected, StringComparison.OrdinalIgnoreCase));
			var (fciResp, fciSw) = Select(card, r, HexUtil.Bytes(r.Aid), $"SELECT AID {r.Aid}");
			if (fciSw != "9000") throw new CardReadException($"SELECT AID {r.Aid} failed with {fciSw}.", r);
			r.AppFciRaw = fciResp;
			r.Fci = Ber.Inner6F(fciResp);
			string a5 = Ber.Find(r.Fci, "A5") ?? r.Fci;   // proprietary template holds the label and PDOL
			r.Label = Ber.Find(a5, "50") is { } lbl ? Ascii(lbl) : "";

			// 3. Transaction log, if the FCI names one (9F4D: SFI, number of records)
			if (opt.ReadLog && Ber.Find(Ber.Find(a5, "BF0C") ?? "", "9F4D") is { Length: 4 } logEntry)
				ReadTransactionLog(card, r, logEntry, catalog);

			// 4. GET PROCESSING OPTIONS with the PDOL filled from terminal defaults
			r.Section("GET PROCESSING OPTIONS");
			string pdol = Ber.Find(a5, "9F38") ?? "";
			r.Un = opt.Un ?? NewUn();               // one unpredictable number for the whole transaction
			string pdolData = FillDol(pdol, opt, r.Un, r);
			r.PdolData = pdolData;
			string gpoData = "83" + HexUtil.BerLength(pdolData.Length / 2) + pdolData;
			var (gpoResp, gpoSw) = Send(card, r, "GET PROCESSING OPTIONS", "80A80000" + (gpoData.Length / 2).ToString("X2") + gpoData + "00");
			if (gpoSw != "9000") throw new CardReadException($"GET PROCESSING OPTIONS failed with {gpoSw}" + (gpoSw == "6985" ? " (conditions of use not satisfied: the card declined the terminal profile in the PDOL data)" : "") + ".", r);
			r.GpoRaw = gpoResp;
			ParseGpo(gpoResp, r);
			r.Trace.Add($"  AIP {r.Aip}: {AipText(r.Aip)}");
			r.Trace.Add($"  AFL {r.Afl}: {AflText(r.Afl)}");

			// 5. READ RECORD for every AFL entry
			r.Section("READ RECORDS");
			if (r.Afl.Length % 8 == 0)
			{
				for (int i = 0; i + 8 <= r.Afl.Length; i += 8)
				{
					int sfi = Convert.ToInt32(r.Afl.Substring(i, 2), 16) >> 3;
					int first = Convert.ToInt32(r.Afl.Substring(i + 2, 2), 16), last = Convert.ToInt32(r.Afl.Substring(i + 4, 2), 16);
					for (int rec = first; rec <= last; rec++)
					{
						var (recResp, recSw) = Send(card, r, $"READ RECORD SFI {sfi} record {rec}", $"00B2{rec:X2}{(sfi << 3) | 4:X2}00");
						r.RecordsRaw.Add((sfi, rec, recResp, recSw));
						if (recSw != "9000") { r.Warnings.Add($"READ RECORD SFI {sfi} record {rec} failed with {recSw}."); continue; }
						r.Records.Add((sfi, rec, recResp));
					}
				}
			}
			else if (r.Afl.Length > 0) r.Warnings.Add($"AFL {r.Afl} is not a multiple of 4 bytes; no records read.");

			// 6. GET DATA: the standard counters, then what the scheme's applet exposes
			var scheme = catalog.FindByAid(r.Aid);
			if (opt.GetData)
			{
				r.Section("GET DATA");
				var tags = new List<string> { "9F36", "9F13", "9F17" };
				if (r.LogFormat.Length == 0) tags.Add("9F4F");
				tags.AddRange(scheme is { GetData.Count: > 0 } ? scheme.GetData : SchemeGetDataTags(scheme?.Name));
				if (opt.FullRead)
				{
					// Every primitive proprietary object the scheme's catalogue names and the
					// records did not carry: 9Fxx / DFxx / Cx / Dx.
					var inRecords = new HashSet<string>(r.Records.SelectMany(rec => Ber.Walk(Ber.Find(rec.Hex, "70") ?? "").Select(t => t.Tag)), StringComparer.OrdinalIgnoreCase);
					foreach (var t in scheme?.Tags.Keys ?? Enumerable.Empty<string>())
						if (IsGetDataCandidate(t) && !inRecords.Contains(t) && !tags.Contains(t, StringComparer.OrdinalIgnoreCase)) tags.Add(t);
					foreach (var t in new[] { "9F14", "9F23", "9F52", "9F53", "9F54", "9F56", "9F58", "9F59", "9F5C", "9F72", "9F75", "9F7D" })
						if (!inRecords.Contains(t) && !tags.Contains(t)) tags.Add(t);
				}
				tags = tags.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
				foreach (var tag in tags)
				{
					var (resp, sw) = Send(card, r, $"GET DATA {tag} ({catalog.ResolveName(tag, scheme)})", $"80CA{tag}00");
					if (sw == "9000" && resp.Length > 0) { r.Data[tag] = Ber.Find(resp, tag) ?? resp; r.GetDataRaw[tag] = resp; }
				}
				if (r.Data.TryGetValue("DF13", out var df13) && scheme?.Name is "Jaywan")
					r.Trace.AddRange(IadDecoder.ApplicationControlRuPay(df13).Select(l => "  " + l));
			}

			// 6b. Full read: the records outside the AFL (SFI 1-20), so the XEMV
			//     image carries everything the card will give.
			if (opt.FullRead) ReadAllRecords(card, r);

			r.Perso = BuildPerso(r);
			r.FullPerso = opt.FullRead ? BuildFullPerso(r) : r.Perso;
			try
			{
				var parser = new EmvTlvParser { Catalog = catalog };
				r.Image = CardImage.Build(parser.ParseEmvData(r.Perso), parser.Scheme);
			}
			catch (Exception ex) { r.Warnings.Add("The read data could not be parsed as an image: " + ex.Message); }

			// 7. Offline data authentication: the certificate chain under the
			//    scheme CA the card names, giving the ICC key CDA needs.
			if (r.Image != null) OfflineDataAuthentication(r, opt);

			// 8. Verdict per stage
			r.Stage("Reset and ATR", StageStatus.Info, $"ATR {r.Atr}", "RESET");
			r.Stage("Application selection", StageStatus.Pass,
				$"{r.Interface}: {r.Aid}{(r.Label.Length > 0 ? " (" + r.Label + ")" : "")}{(r.Aids.Count > 1 ? $", {r.Aids.Count} applications listed" : "")}", "APPLICATION SELECTION");
			if (r.Sections.Any(s => s.Title == "TRANSACTION LOG"))
				r.Stage("Transaction log", r.Log.Count > 0 ? StageStatus.Pass : StageStatus.Warn,
					r.Log.Count > 0 ? $"{r.Log.Count} record(s) read{(r.LogFormat.Length > 0 ? ", decoded with 9F4F" : ", raw (no 9F4F)")}" : "Log named in the FCI but no record could be read", "TRANSACTION LOG");
			else r.Stage("Transaction log", StageStatus.NotRun, "Card has no log entry (9F4D)");
			int missing = r.Warnings.Count(w => w.StartsWith("READ RECORD"));
			r.Stage("GPO and records", missing == 0 ? StageStatus.Pass : StageStatus.Fail,
				$"AIP {r.Aip}, {r.Records.Count} record(s) read{(missing > 0 ? $", {missing} failed" : "")}", "READ RECORDS");
			r.Stages[^1].Evidence.InsertRange(0, r.SectionLines("GET PROCESSING OPTIONS"));
			if (opt.GetData) r.Stage("GET DATA", StageStatus.Info, string.Join(", ", r.Data.Select(d => $"{d.Key} {d.Value}")), "GET DATA");
			if (r.Image != null) CardholderDataChecks(r);
			if (r.Image != null) ProcessingRestrictions(r, opt);
			r.Stage("Offline data authentication",
				r.OdaVerified == true ? StageStatus.Pass : r.OdaVerified == false ? StageStatus.Fail : r.Warnings.Any(w => w.StartsWith("CA key")) ? StageStatus.Warn : StageStatus.NotRun,
				r.OdaVerified == true ? string.Join(", ", r.OdaLines) + (r.IccKey != null ? $"; ICC key {r.IccKey.Bytes * 8}-bit recovered" : "")
				: r.OdaVerified == false ? string.Join(", ", r.OdaLines)
				: r.Warnings.FirstOrDefault(w => w.StartsWith("CA key")) ?? "No certificates on the card", "OFFLINE DATA AUTHENTICATION");
			if (r.OdaVerified == false) SetTvr(r, 1, r.Image?.First("93") != null ? Tvr1SdaFailed : Tvr1DdaFailed);
			else if (r.OdaVerified == null && r.Image?.First("8F") != null) SetTvr(r, 1, Tvr1OdaNotPerformed);
			if (r.Image != null && r.GpoAc != null)
			{
				// EMV-mode contactless: the card decided in the GPO; the terminal's risk
				// management and action analysis have no GENERATE AC to drive.
				r.Stage("Terminal risk management", StageStatus.Info, "Not applicable: EMV-mode contactless, the card completed the transaction in the GPO response");
				r.Stage("Terminal action analysis", StageStatus.Info, $"Not applicable: the card decided at GPO ({LiveTransaction.CidName(r.GpoAc.Cid)}); TVR {r.Tvr}");
				r.TerminalDecision = LiveTransaction.CidName(r.GpoAc.Cid);
			}
			else if (r.Image != null)
			{
				TerminalRiskManagement(r, opt);
				r.TerminalDecision = TerminalActionAnalysis(r, opt);
			}
			RunChecks(r, null, catalog, null);
			return r;
		}

		// The personalisation-validation checks are recomputed after every
		// read, transaction or ODA run so they see the latest captured data.
		public static void RunChecks(CardReadResult r, LiveTransactionResult? txn, TagCatalog catalog, LiveTransactionOptions? keys)
		{
			r.Checks.Clear();
			try { r.Checks.AddRange(PvtChecks.Run(r, txn, catalog, keys)); }
			catch (Exception ex) { r.Warnings.Add("Validation checks could not be completed: " + ex.Message); }
		}

		// ── Cardholder data: PAN, expiry, name ───────────────────────────
		// The points a personalisation check looks at first: a Luhn-valid PAN
		// that agrees with track 2, an expiry that is a real date in the
		// future and agrees with track 2, and a cardholder name in the ISO
		// 7813 form SURNAME/FIRST NAME, i.e. with the "/" separator.
		public sealed class DataCheck
		{
			public string Point = "", Value = "", Note = "";
			public bool Ok;
			public bool Warn;   // passed with a remark (for instance a name missing on the contactless interface)
		}

		private static void CardholderDataChecks(CardReadResult r)
		{
			var img = r.Image!;
			var checks = new List<DataCheck>();
			r.Section("CARDHOLDER DATA");

			// PAN
			string? pan = img.PanDigits;
			string? t2 = img.Track2?.ToUpperInvariant();
			bool clIface = r.Interface == "contactless" || r.GpoAc != null;
			if (img.PanFromTrack2) checks.Add(new DataCheck { Point = "Card number source", Value = "track 2 (57)", Ok = clIface, Warn = clIface, Note = clIface ? "no 5A in the contactless records: the PAN is taken from track 2 equivalent data, as the contactless kernels allow" : "no 5A in the records: the PAN is only in track 2 (5A is mandatory over contact)" });
			if (img.ExpiryFromTrack2) checks.Add(new DataCheck { Point = "Expiry source", Value = "track 2 (57)", Ok = clIface, Warn = clIface, Note = clIface ? "no 5F24 in the contactless records: the expiry is taken from track 2 (YYMM, last day of the month)" : "no 5F24 in the records: the expiry is only in track 2 (5F24 is mandatory over contact)" });
			string? t2Pan = t2 != null && t2.IndexOf('D') is var sep && sep > 0 ? t2.Substring(0, sep) : null;
			if (pan == null) checks.Add(new DataCheck { Point = "Card number (5A)", Value = "absent", Ok = false, Note = "no PAN in the records" });
			else
			{
				bool digits = pan.All(char.IsDigit), len = pan.Length is >= 12 and <= 19, luhn = digits && CertificationEngine.Luhn(pan);
				checks.Add(new DataCheck
				{
					Point = "Card number (5A)", Value = pan, Ok = digits && len && luhn,
					Note = !digits ? "not all digits" : !len ? $"{pan.Length} digits, expected 12-19" : !luhn ? "Luhn check digit wrong" : "Luhn OK"
				});
				if (t2Pan != null)
					checks.Add(new DataCheck { Point = "Card number in track 2 (57)", Value = t2Pan, Ok = t2Pan == pan, Note = t2Pan == pan ? "same as 5A" : "differs from 5A" });
			}

			// Expiry
			string? exp = img.Expiry;
			if (exp == null) checks.Add(new DataCheck { Point = "Expiry (5F24)", Value = "absent", Ok = false, Note = "no expiry date in the records" });
			else
			{
				bool parsed = exp.Length == 6 && exp.All(char.IsDigit)
					&& int.TryParse(exp.Substring(2, 2), out int mm) && mm is >= 1 and <= 12
					&& int.TryParse(exp.Substring(4, 2), out int dd) && dd is >= 1 and <= 31;
				DateTime? date = null;
				if (parsed)
				{
					int y = 2000 + int.Parse(exp.Substring(0, 2)), m = int.Parse(exp.Substring(2, 2)), d = int.Parse(exp.Substring(4, 2));
					if (d <= DateTime.DaysInMonth(y, m)) date = new DateTime(y, m, d);
				}
				bool future = date != null && date.Value.Date >= DateTime.Today;
				checks.Add(new DataCheck
				{
					Point = "Expiry (5F24)", Value = exp, Ok = date != null && future,
					Note = date == null ? "not a valid YYMMDD date" : !future ? $"expired on {date:yyyy-MM-dd}" : $"valid until {date:yyyy-MM-dd}"
				});
				if (t2 != null && t2.IndexOf('D') is var s2 && s2 > 0 && t2.Length >= s2 + 5)
				{
					string t2Exp = t2.Substring(s2 + 1, 4);
					checks.Add(new DataCheck { Point = "Expiry in track 2 (57)", Value = t2Exp, Ok = t2Exp == exp.Substring(0, 4), Note = t2Exp == exp.Substring(0, 4) ? "same YYMM as 5F24" : "differs from 5F24" });
				}
				if (img.Effective is { Length: 6 } eff && eff.All(char.IsDigit) && date != null)
				{
					bool okEff = string.CompareOrdinal(eff, exp) <= 0;
					checks.Add(new DataCheck { Point = "Effective date (5F25)", Value = eff, Ok = okEff, Note = okEff ? "not after the expiry" : "after the expiry date" });
				}
			}

			// Cardholder name
			string? nameHex = img.First("5F20");
			bool contactless = r.Interface == "contactless";   // 5F20 is not mandatory over contactless: remarks, not failures
			if (nameHex == null) checks.Add(new DataCheck { Point = "Cardholder name (5F20)", Value = "absent", Ok = contactless, Warn = contactless, Note = contactless ? "no name in the contactless records (not mandatory on this interface)" : "no name in the records" });
			else
			{
				string name;
				try { name = Encoding.ASCII.GetString(HexUtil.Bytes(nameHex)); } catch { name = ""; }
				bool ascii = name.Length > 0 && name.All(c => c >= 0x20 && c < 0x7F);
				bool separator = name.Contains('/');
				bool blank = name.Trim().Length == 0 || name.Trim('/', ' ').Length == 0;
				bool good = ascii && separator && !blank;
				checks.Add(new DataCheck
				{
					Point = "Cardholder name (5F20)", Value = name.TrimEnd(), Ok = good || contactless, Warn = !good && contactless,
					Note = (!ascii ? "not printable ASCII" : blank ? "empty" : !separator ? "NO SEPARATOR: expected SURNAME/FIRST NAME with \"/\"" : "surname/first-name separator present") + (!good && contactless ? " (warning only: 5F20 is not mandatory on the contactless interface)" : "")
				});
			}

			foreach (var c in checks) r.Trace.Add($"  {(c.Ok ? (c.Warn ? "WARN" : "OK  ") : "FAIL")} {c.Point}: {c.Value} — {c.Note}");
			r.DataChecks.AddRange(checks);
			var failed = checks.Where(c => !c.Ok).ToList();
			var remarks = checks.Where(c => c.Ok && c.Warn).ToList();
			r.Stage("Cardholder data", failed.Count > 0 ? StageStatus.Fail : remarks.Count > 0 ? StageStatus.Warn : StageStatus.Pass,
				failed.Count > 0 ? string.Join("; ", failed.Select(c => $"{c.Point}: {c.Note}"))
					: remarks.Count > 0 ? string.Join("; ", remarks.Select(c => $"{c.Point}: {c.Note}"))
					: "PAN, expiry and cardholder name are well formed and consistent", "CARDHOLDER DATA");
		}

		// ── Transaction log (Book 3 §10.3 / Book 4 §6.5) ─────────────────
		private static void ReadTransactionLog(ICardTransport card, CardReadResult r, string logEntry, TagCatalog catalog)
		{
			r.Section("TRANSACTION LOG");
			int sfi = Convert.ToInt32(logEntry.Substring(0, 2), 16), max = Convert.ToInt32(logEntry.Substring(2, 2), 16);
			r.Trace.Add($"Log entry 9F4D {logEntry}: SFI {sfi}, up to {max} records");
			var (fmt, fmtSw) = Send(card, r, "GET DATA 9F4F (Log Format)", "80CA9F4F00");
			if (fmtSw == "9000") { r.LogFormat = Ber.Find(fmt, "9F4F") ?? fmt; r.Data["9F4F"] = r.LogFormat; }
			else r.Warnings.Add($"Log format (9F4F) not available: {fmtSw} ({SwText(fmtSw)}); records are shown raw.");

			for (int rec = 1; rec <= max; rec++)
			{
				var (resp, sw) = Send(card, r, $"READ RECORD log SFI {sfi} record {rec}", $"00B2{rec:X2}{(sfi << 3) | 4:X2}00");
				if (sw != "9000")
				{
					if (rec == 1) r.Warnings.Add($"Log record 1 not readable: {sw} ({SwText(sw)}).");
					break;
				}
				var entry = new CardLogEntry { Record = rec, Hex = resp };
				if (r.LogFormat.Length > 0)
				{
					int i = 0;
					foreach (var (tag, len) in DolEntries(r.LogFormat))
					{
						if (i + len * 2 > resp.Length) break;
						entry.Fields.Add((tag, resp.Substring(i, len * 2)));
						i += len * 2;
					}
					r.Trace.Add("  " + string.Join("  ", entry.Fields.Select(f => $"{f.Tag} {catalog.ResolveName(f.Tag, null)} {f.Value}")));
				}
				r.Log.Add(entry);
			}
			r.Trace.Add(r.Log.Count == 0 ? "No log records read." : $"{r.Log.Count} log record(s).");
		}

		public static IEnumerable<(string Tag, int Len)> DolEntries(string dol)
		{
			int i = 0;
			while (i + 2 <= dol.Length)
			{
				string tag = dol.Substring(i, 2); i += 2;
				if ((Convert.ToInt32(tag, 16) & 0x1F) == 0x1F)
					while (i + 2 <= dol.Length) { tag += dol.Substring(i, 2); i += 2; if ((Convert.ToInt32(tag.Substring(tag.Length - 2), 16) & 0x80) == 0) break; }
				if (i + 2 > dol.Length) yield break;
				int len = Convert.ToInt32(dol.Substring(i, 2), 16); i += 2;
				yield return (tag.ToUpperInvariant(), len);
			}
		}

		// Proprietary data objects worth a GET DATA per scheme.
		public static IEnumerable<string> SchemeGetDataTags(string? scheme) => scheme switch
		{
			"Jaywan" => new[] { "DF13", "DF34", "DF3B" },
			"MasterCard" => new[] { "9F6E", "9F7E" },
			"Visa" => new[] { "9F7F" },
			_ => Array.Empty<string>()
		};

		// ── Offline data authentication on the read image ─────────────────
		private static void OfflineDataAuthentication(CardReadResult r, ReadOptions opt)
		{
			var img = r.Image!;
			r.Section("OFFLINE DATA AUTHENTICATION");
			r.Trace.Add($"AIP {r.Aip}: {AipText(r.Aip)}");
			string? index = img.First("8F");
			string rid = r.Aid.Length >= 10 ? r.Aid.Substring(0, 10) : "";
			if (index == null || img.First("90") == null) { r.Trace.Add("No CA index (8F) / issuer certificate (90): the card offers no offline data authentication."); return; }
			var ca = opt.CaLookup?.Invoke(rid, index);
			if (ca == null)
			{
				r.Trace.Add($"CA public key RID {rid} index {index} is not in the CA dictionary: certificates not verified, CDA not possible.");
				r.Warnings.Add($"CA key RID {rid} index {index} missing: add it under CA keys to verify the certificates and run CDA.");
				return;
			}
			r.Trace.Add($"CA public key RID {rid} index {index}: {ca.Bytes * 8}-bit, exponent {ca.ExponentHex}");
			r.CaKeyUsed = ca;

			var issuer = EmvCertificates.VerifyIssuerCert(ca, img.First("90")!, img.First("92") ?? "", img.First("9F32") ?? "03", img.PanDigits ?? "");
			r.Trace.Add($"[Issuer certificate 90] {(issuer.Verified ? "VERIFIED" : "FAILED")}");
			r.Trace.AddRange(issuer.Lines.Select(l => "  " + l));
			r.Trace.AddRange(issuer.Problems.Select(p => "  ! " + p));
			r.OdaLines.Add($"Issuer certificate {(issuer.Verified ? "verified" : "FAILED")}");
			if (!issuer.Verified || issuer.Key == null) { r.OdaVerified = false; return; }
			r.IssuerKey = issuer.Key;

			var notes = new List<string>();
			string staticData = img.StaticDataToBeAuthenticated(r.Afl, r.Aip, notes);
			r.Trace.AddRange(notes.Select(n => "  static data: " + n));
			if (img.First("93") is { } ssad)
			{
				var s = EmvCertificates.VerifySsad(issuer.Key, ssad, staticData);
				r.Trace.Add($"[Signed static application data 93] {(s.Verified ? "VERIFIED" : "FAILED")}");
				r.Trace.AddRange(s.Lines.Select(l => "  " + l));
				r.Trace.AddRange(s.Problems.Select(p => "  ! " + p));
				r.OdaLines.Add($"SSAD {(s.Verified ? "verified" : "FAILED")}");
				r.OdaVerified = s.Verified;
			}
			if (img.First("9F46") is { } cert9F46)
			{
				var icc = EmvCertificates.VerifyIccCert(issuer.Key, cert9F46, img.First("9F48") ?? "", img.First("9F47") ?? "03", staticData, img.PanDigits ?? "");
				if (!icc.Verified)
				{
					// Not signed over the AFL-flagged records + AIP as read: search
					// every static-data set the card could have been signed over.
					var tried = new List<string>();
					foreach (var (label, data) in CertificationEngine.StaticDataCandidates(img))
					{
						var alt = EmvCertificates.VerifyIccCert(issuer.Key, cert9F46, img.First("9F48") ?? "", img.First("9F47") ?? "03", data, img.PanDigits ?? "");
						if (alt.Verified) { icc = alt; r.Trace.Add($"[ICC certificate 9F46] signs {label}, not the AFL-flagged records as read"); break; }
						tried.Add(label);
					}
					// A dual-interface card can carry one ICC certificate per interface
					// in the records read; the first one found may belong to the other
					// interface. Try every other 9F46 with its own 9F47 / 9F48.
					foreach (var occ in img.Occurrences("9F46").Skip(1))
					{
						if (icc.Verified) break;
						string rem = img.Tags.FirstOrDefault(t => t.Tag == "9F48" && t.Dgi == occ.Dgi)?.Value ?? img.First("9F48") ?? "";
						string exp = img.Tags.FirstOrDefault(t => t.Tag == "9F47" && t.Dgi == occ.Dgi)?.Value ?? img.First("9F47") ?? "03";
						var other = EmvCertificates.VerifyIccCert(issuer.Key, occ.Value, rem, exp, staticData, img.PanDigits ?? "");
						if (!other.Verified) foreach (var (label, data) in CertificationEngine.StaticDataCandidates(img)) { other = EmvCertificates.VerifyIccCert(issuer.Key, occ.Value, rem, exp, data, img.PanDigits ?? ""); if (other.Verified) break; }
						if (other.Verified) { icc = other; r.Trace.Add($"[ICC certificate 9F46] the first 9F46 is not this interface's certificate; the one in {(occ.Dgi.Length > 0 ? "DGI " + occ.Dgi : "a later record")} verifies"); }
					}
					if (!icc.Verified)
					{
						r.Trace.Add("  Static data sets tried without a match:");
						r.Trace.AddRange(tried.Select(t => "    - " + t));
					}
				}
				r.Trace.Add($"[ICC certificate 9F46] {(icc.Verified ? "VERIFIED" : "FAILED")}");
				r.Trace.AddRange(icc.Lines.Select(l => "  " + l));
				r.Trace.AddRange(icc.Problems.Select(p => "  ! " + p));
				if (icc.Key != null) r.Trace.Add($"  ICC public key modulus {icc.Key.ModulusHex}");
				r.OdaLines.Add($"ICC certificate {(icc.Verified ? "verified" : "FAILED")}");
				r.OdaVerified = icc.Verified && r.OdaVerified != false;
				if (icc.Verified) r.IccKey = icc.Key;
			}
			else if (img.First("93") == null) { r.Trace.Add("No ICC certificate (9F46) and no SSAD (93)."); }
		}

		public static string AipText(string aip)
		{
			if (aip.Length != 4) return "?";
			int b1 = Convert.ToInt32(aip.Substring(0, 2), 16), b2 = Convert.ToInt32(aip.Substring(2, 2), 16);
			var f = new List<string>();
			if ((b1 & 0x40) != 0) f.Add("SDA");
			if ((b1 & 0x20) != 0) f.Add("DDA");
			if ((b1 & 0x10) != 0) f.Add("cardholder verification");
			if ((b1 & 0x08) != 0) f.Add("terminal risk management");
			if ((b1 & 0x04) != 0) f.Add("issuer authentication (EXTERNAL AUTHENTICATE)");
			if ((b1 & 0x01) != 0) f.Add("CDA");
			if ((b2 & 0x80) != 0) f.Add("EMV mode (contactless)");
			if ((b2 & 0x01) != 0) f.Add("relay resistance");
			return f.Count == 0 ? "no features flagged" : string.Join(", ", f);
		}

		public static string AflText(string afl)
		{
			if (afl.Length == 0 || afl.Length % 8 != 0) return afl.Length == 0 ? "none" : "malformed";
			var parts = new List<string>();
			for (int i = 0; i < afl.Length; i += 8)
			{
				int sfi = Convert.ToInt32(afl.Substring(i, 2), 16) >> 3, first = Convert.ToInt32(afl.Substring(i + 2, 2), 16), last = Convert.ToInt32(afl.Substring(i + 4, 2), 16), oda = Convert.ToInt32(afl.Substring(i + 6, 2), 16);
				parts.Add($"SFI {sfi} records {first}-{last}" + (oda > 0 ? $" ({oda} signed)" : ""));
			}
			return string.Join("; ", parts);
		}

		// ── Directory parsing ────────────────────────────────────────────
		private static void ListPpse(string fci, CardReadResult r)
		{
			string inner = Ber.Inner6F(fci);
			string a5 = Ber.Find(inner, "A5") ?? inner;
			string bf0c = Ber.Find(a5, "BF0C") ?? a5;
			foreach (var entry in Ber.All(bf0c, "61")) AddEntry(entry, r);
		}

		private static void AddEntry(string entry61, CardReadResult r)
		{
			if (Ber.Find(entry61, "4F") is not { } aid || r.Aids.Contains(aid, StringComparer.OrdinalIgnoreCase)) return;
			r.Aids.Add(aid);
			if (Ber.Find(entry61, "9F12") is { } preferredName) r.AidLabels[aid] = Ascii(preferredName);
			else if (Ber.Find(entry61, "50") is { } label) r.AidLabels[aid] = Ascii(label);
		}

		private static void ListPse(ICardTransport card, string fci, CardReadResult r)
		{
			string a5 = Ber.Find(Ber.Inner6F(fci), "A5") ?? "";
			string? sfiHex = Ber.Find(a5, "88");
			if (sfiHex == null) return;
			int sfi = Convert.ToInt32(sfiHex, 16);
			for (int rec = 1; rec <= 10; rec++)
			{
				var (resp, sw) = Send(card, r, $"READ RECORD PSE SFI {sfi} record {rec}", $"00B2{rec:X2}{(sfi << 3) | 4:X2}00");
				if (sw != "9000") break;
				r.PseRecordsRaw.Add(resp);
				string body = Ber.Find(resp, "70") ?? resp;
				foreach (var entry in Ber.All(body, "61")) AddEntry(entry, r);
			}
		}

		// ── GPO ──────────────────────────────────────────────────────────
		// One GENERATE AC (or EMV-mode GPO) response: format 1 (80) or the 77 template.
		public sealed record AcResponse(string Cid, string Atc, string Ac, string Iad, string Sdad, string TlvsWithoutSdad);

		public static AcResponse ParseAc(string resp, CardReadResult r)
		{
			if (resp.StartsWith("80", StringComparison.OrdinalIgnoreCase))
			{
				string body = Ber.Find(resp, "80") ?? "";
				if (body.Length < 22) throw new CardReadException("GENERATE AC format 1 response is too short.", r);
				return new AcResponse(body.Substring(0, 2), body.Substring(2, 4), body.Substring(6, 16), body.Substring(22), "", "");
			}
			if (resp.StartsWith("77", StringComparison.OrdinalIgnoreCase))
			{
				string body = Ber.Find(resp, "77") ?? "";
				var sb = new StringBuilder();
				foreach (var (tag, value) in Ber.Walk(body))
					if (tag != "9F4B") sb.Append(Ber.Make(tag, value));
				return new AcResponse(Ber.Find(body, "9F27") ?? "", Ber.Find(body, "9F36") ?? "", Ber.Find(body, "9F26") ?? "", Ber.Find(body, "9F10") ?? "", Ber.Find(body, "9F4B") ?? "", sb.ToString());
			}
			throw new CardReadException("GENERATE AC response is neither format 1 (80) nor format 2 (77).", r);
		}

		private static void ParseGpo(string resp, CardReadResult r)
		{
			if (resp.StartsWith("80", StringComparison.OrdinalIgnoreCase))
			{
				string body = Ber.Find(resp, "80") ?? "";
				if (body.Length < 4) throw new CardReadException("GPO format 1 response is too short.", r);
				r.Aip = body.Substring(0, 4);
				r.Afl = body.Substring(4);
				r.GpoResponse = Ber.Make("82", r.Aip) + (r.Afl.Length > 0 ? Ber.Make("94", r.Afl) : "");
			}
			else if (resp.StartsWith("77", StringComparison.OrdinalIgnoreCase))
			{
				string body = Ber.Find(resp, "77") ?? "";
				r.Aip = Ber.Find(body, "82") ?? "";
				r.Afl = Ber.Find(body, "94") ?? "";
				r.GpoResponse = body;
				// EMV-mode contactless (qVSDC and alike): the cryptogram, or the fDDA
				// signature, comes back in the GPO itself and there is no GENERATE AC.
				if (Ber.Find(body, "9F26") != null || Ber.Find(body, "9F4B") != null)
				{
					r.GpoAc = ParseAc(resp, r);
					r.Trace.Add($"  EMV-mode contactless: the GPO response carries the cryptogram (CID {r.GpoAc.Cid}, ATC {r.GpoAc.Atc}{(r.GpoAc.Sdad.Length > 0 ? ", fDDA signature 9F4B" : ", AC " + r.GpoAc.Ac)})");
				}
			}
			else throw new CardReadException($"GPO response starts with {resp.Substring(0, Math.Min(2, resp.Length))}, expected 80 or 77.", r);
		}

		// PDOL / DOL filling from terminal defaults; unknown tags are zeros.
		public static string FillDol(string dol, ReadOptions opt, CardReadResult? r = null) => FillDol(dol, opt, opt.Un ?? NewUn(), r);

		public static string NewUn() => HexUtil.Hex(RandomNumberGenerator.GetBytes(4));

		// overrides: values decided during the transaction (91 issuer
		// authentication data, 8A response code) that beat the defaults.
		public static string FillDol(string dol, ReadOptions opt, string un, CardReadResult? r, IDictionary<string, string>? overrides = null)
		{
			var sb = new StringBuilder();
			int i = 0;
			while (i + 2 <= dol.Length)
			{
				string tag = dol.Substring(i, 2); i += 2;
				if ((Convert.ToInt32(tag, 16) & 0x1F) == 0x1F)
				{
					while (i + 2 <= dol.Length) { tag += dol.Substring(i, 2); i += 2; if ((Convert.ToInt32(tag.Substring(tag.Length - 2), 16) & 0x80) == 0) break; }
				}
				if (i + 2 > dol.Length) break;
				int len = Convert.ToInt32(dol.Substring(i, 2), 16); i += 2;
				string value = overrides != null && overrides.TryGetValue(tag.ToUpperInvariant(), out var ov) ? ov
					: opt.Terminal.TryGetValue(tag.ToUpperInvariant(), out var tv) ? tv
					: tag.ToUpperInvariant() switch
				{
					"9F66" => opt.Ttq,
					"8A" => "3030",
					"9F45" => "0000",
					"9F4C" => "0000000000000000",
					"9F53" => "52",
					"91" => "",
					"9F02" => opt.Amount,
					"9F03" => "000000000000",
					"9F1A" => opt.Country,
					"5F2A" => opt.Currency,
					"95" => "0000000000",
					"9A" => opt.Date,
					"9F21" => opt.Time,
					"9C" => "00",
					"9F37" => un,
					"9F35" => "22",
					"9F33" => "E0F8C8",
					"9F40" => "F000F0A001",
					"9F34" => "000000",
					"9F1D" => "6C00000000000000",
					"9F6E" => "D8004000",
					"9F7A" => "01",
					"9F1E" => "3030303030303031",
					"9F09" => "0002",
					"9F15" => "5999",
					"9F16" => "303030303030303030303030303030",
					"9F4E" => "544C562050415253455220544553542020202020",
					_ => ""
				};
				value = Fit(value, len);
				r?.Trace.Add($"  {(overrides == null ? "PDOL" : "DOL ")} {tag} ({len}) = {value}");
				sb.Append(value);
			}
			return sb.ToString();
		}

		private static string Fit(string hex, int bytes)
		{
			int want = bytes * 2;
			if (hex.Length == want) return hex;
			if (hex.Length > want) return hex.Substring(0, want);
			return hex + new string('0', want - hex.Length);
		}

		// ── The image in XEMV form ───────────────────────────────────────
		// DGI 9102 = FCI (inside 6F), 9104 = AIP + AFL (+ rest of the GPO
		// template), SFI||record = the record as read (70 …).
		// Everything read, as XEMV: FCI (9102), GPO (9104), every record by its
		// SFI and number (DGI = SFI || record, as EMV CPS numbers them), the PSE
		// directory records, and each GET DATA object as a DGI named by its tag.
		public static string BuildFullPerso(CardReadResult r)
		{
			var parts = new List<string>();
			if (r.Fci.Length > 0) parts.Add(Dgi("9102", r.Fci));
			if (r.GpoResponse.Length > 0) parts.Add(Dgi("9104", r.GpoResponse));
			var all = r.Records.Concat(r.ExtraRecords).GroupBy(x => (x.Sfi, x.Rec)).Select(g => g.First()).OrderBy(x => x.Sfi).ThenBy(x => x.Rec);
			foreach (var (sfi, rec, hex) in all) parts.Add(Dgi($"{sfi:X2}{rec:X2}", hex));
			foreach (var (tag, value) in r.Data.Where(d => d.Key.Length == 4).OrderBy(d => d.Key, StringComparer.Ordinal))
				parts.Add(Dgi(tag, tag + HexUtil.BerLength(value.Length / 2) + value));
			return "XEMV" + string.Join("~", parts);
		}

		private static bool IsGetDataCandidate(string tag)
		{
			if (tag.Length != 4 || !HexUtil.IsHex(tag)) return false;
			int b1 = Convert.ToInt32(tag.Substring(0, 2), 16);
			if ((b1 & 0x20) != 0) return false;            // constructed: templates are not GET DATA objects
			return tag.StartsWith("9F") || tag.StartsWith("DF") || (b1 & 0xC0) == 0xC0;
		}

		// SFI 1-20, records 1-16, skipping what the AFL already read: stop a file
		// at the first record that is missing; skip a file the card does not have.
		private static void ReadAllRecords(ICardTransport card, CardReadResult r)
		{
			r.Section("READ ALL RECORDS");
			r.Trace.Add("Full read: every record of SFI 1 to 20 outside the AFL.");
			var done = new HashSet<(int, int)>(r.RecordsRaw.Select(x => (x.Sfi, x.Rec)));
			for (int sfi = 1; sfi <= 20; sfi++)
			{
				for (int rec = 1; rec <= 16; rec++)
				{
					if (done.Contains((sfi, rec))) continue;
					var (resp, sw) = Send(card, r, $"READ RECORD SFI {sfi} record {rec} (full read)", $"00B2{rec:X2}{(sfi << 3) | 4:X2}00");
					if (sw == "9000" && resp.Length > 0) { r.ExtraRecords.Add((sfi, rec, resp)); continue; }
					if (sw is "6A82" or "6A81" or "6986" or "6985" or "6982") break;   // no such file, or not readable
					if (sw == "6A83") break;                                           // no more records in this file
				}
			}
			r.Trace.Add($"Full read: {r.ExtraRecords.Count} record(s) outside the AFL.");
		}

		// No directory: every scheme's listed AIDs, then each RID by partial
		// selection with "next occurrence" to list every application under it.
		private static void TryCandidateAids(ICardTransport card, CardReadResult r, TagCatalog catalog)
		{
			var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var s in catalog.Schemes)
			{
				foreach (var aid in s.Aids)
				{
					if (!tried.Add(aid)) continue;
					var (resp, sw) = Select(card, r, HexUtil.Bytes(aid), $"SELECT {aid} ({s.Name})");
					if (sw is "9000" or "6283" && Ber.Find(Ber.Inner6F(resp), "84") is { } df && !r.Aids.Contains(df, StringComparer.OrdinalIgnoreCase))
					{ r.Aids.Add(df); if (Ber.Find(Ber.Find(Ber.Inner6F(resp), "A5") ?? "", "50") is { } lb) r.AidLabels[df] = Ascii(lb); }
				}
				if (s.Rid.Length == 0 || !tried.Add(s.Rid)) continue;
				string? last = null;
				for (int n = 0; n < 8; n++)
				{
					string p2 = n == 0 ? "00" : "02";
					string apdu = "00A404" + p2 + (s.Rid.Length / 2).ToString("X2") + s.Rid + "00";
					var (resp, sw) = Send(card, r, n == 0 ? $"SELECT RID {s.Rid} ({s.Name}, partial)" : $"SELECT RID {s.Rid} ({s.Name}, next occurrence)", apdu);
					if (sw is not ("9000" or "6283")) break;
					string? df = Ber.Find(Ber.Inner6F(resp), "84");
					if (df == null || df.Equals(last, StringComparison.OrdinalIgnoreCase)) break;
					last = df;
					if (!r.Aids.Contains(df, StringComparer.OrdinalIgnoreCase))
					{
						r.Aids.Add(df);
						if (Ber.Find(Ber.Find(Ber.Inner6F(resp), "A5") ?? "", "50") is { } lb) r.AidLabels[df] = Ascii(lb);
					}
				}
			}
		}

		public static string BuildPerso(CardReadResult r)
		{
			var parts = new List<string>();
			if (r.Fci.Length > 0) parts.Add(Dgi("9102", r.Fci));
			if (r.GpoResponse.Length > 0) parts.Add(Dgi("9104", r.GpoResponse));
			foreach (var (sfi, rec, hex) in r.Records) parts.Add(Dgi($"{sfi:X2}{rec:X2}", hex));
			return "XEMV" + string.Join("~", parts);
		}

		private static string Dgi(string code, string tlvs)
		{
			int n = tlvs.Length / 2;
			string len = n < 0x80 ? n.ToString("X2") : n <= 0xFF ? "81" + n.ToString("X2") : "82" + n.ToString("X4");
			return code + len + tlvs;
		}

		// ── APDU plumbing ────────────────────────────────────────────────
		private static (string Resp, string Sw) Select(ICardTransport card, CardReadResult r, byte[] name, string what)
			=> Send(card, r, what, "00A40400" + name.Length.ToString("X2") + HexUtil.Hex(name) + "00");

		public static (string Resp, string Sw) Send(ICardTransport card, CardReadResult r, string what, string apduHex)
		{
			r.Trace.Add($"> {what}");
			r.Trace.Add($"  {MaskPlaintextPin(apduHex)}");
			byte[] resp = card.Transmit(HexUtil.Bytes(apduHex));
			// T=0 conventions: 61xx → GET RESPONSE, 6Cxx → resend with Le = xx
			for (int guard = 0; guard < 4 && resp.Length >= 2; guard++)
			{
				if (resp[^2] == 0x61)
				{
					var more = card.Transmit(HexUtil.Bytes("00C00000" + resp[^1].ToString("X2")));
					resp = resp.Take(resp.Length - 2).Concat(more).ToArray();
				}
				else if (resp[^2] == 0x6C)
				{
					resp = card.Transmit(HexUtil.Bytes(apduHex.Substring(0, apduHex.Length - 2) + resp[^1].ToString("X2")));
				}
				else break;
			}
			if (resp.Length < 2) throw new CardReadException($"{what}: the card returned {resp.Length} bytes, no status word.", r);
			string sw = HexUtil.Hex(resp, resp.Length - 2, 2);
			string body = HexUtil.Hex(resp, 0, resp.Length - 2);
			r.Trace.Add($"< {(body.Length > 0 ? body + " " : "")}{sw}{(sw == "9000" ? "" : "  (" + SwText(sw) + ")")}");
			return (body, sw);
		}

		// The trace, progress window and reports must never show a cardholder PIN.
		// Plaintext VERIFY (P2 80) carries it in clear in the format 2 block; keep the
		// control and length nibbles and the padding so the block format can still be checked.
		public static string MaskPlaintextPin(string apduHex)
		{
			if (!apduHex.StartsWith("0020008008", StringComparison.OrdinalIgnoreCase) || apduHex.Length < 26) return apduHex;
			int len = Convert.ToInt32(apduHex.Substring(11, 1), 16);
			if (len is < 4 or > 12) return apduHex;
			return apduHex.Substring(0, 12) + new string('*', len) + apduHex.Substring(12 + len);
		}

		// Which interface the card was read through. A dual-interface card answers
		// the PPSE over contact as well, so the directory alone misleads: the
		// operator's choice wins, then what the reader calls itself, then the directory.
		public static string InterfaceOf(ReadInterface chosen, string readerName, bool viaPpse) => InterfaceOf(chosen, readerName, "", viaPpse);
		public static string InterfaceOf(ReadInterface chosen, string readerName, string atr, bool viaPpse)
		{
			if (chosen == ReadInterface.Contact) return "contact";
			if (chosen == ReadInterface.Contactless) return "contactless";
			return ReaderHint(readerName) ?? AtrHint(atr) ?? (viaPpse ? "contactless" : "contact");
		}

		// PC/SC builds the ATR of a contactless card itself (PC/SC part 3): TS 3B,
		// T0 8x (only TD1, x historical bytes), TD1 80, TD2 01, then the ATS
		// historical bytes. A contact card presents its own ATR, which almost
		// always carries TA1 or another structure. So that shape says contactless.
		public static string? AtrHint(string atr)
		{
			if (atr.Length < 8) return null;
			string a = atr.ToUpperInvariant();
			if (a.StartsWith("3B8") && a.Substring(4, 4) == "8001") return "contactless";
			return "contact";
		}

		public static string? ReaderHint(string readerName)
		{
			string n = " " + (readerName ?? "").ToLowerInvariant().Replace('_', ' ').Replace('-', ' ') + " ";
			if (n.Contains("contactless") || n.Contains(" cl ") || n.Contains("picc") || n.Contains("nfc") || n.Contains(" rf ")) return "contactless";
			if (n.Contains("contact") || n.Contains(" icc ") || n.Contains(" sam ")) return "contact";
			return null;
		}

		// TTQ byte 1 bit 1 asks a qVSDC card to sign (fDDA). A terminal that goes
		// online does not need it, and asking for it makes the card do extra
		// work, so the bit is set only when offline data authentication is planned.
		public static string TtqWithOda(string ttq, bool oda)
		{
			if (ttq.Length != 8 || !HexUtil.IsHex(ttq)) return ttq;
			int b1 = Convert.ToInt32(ttq.Substring(0, 2), 16);
			b1 = oda ? b1 | 0x01 : b1 & ~0x01;
			return b1.ToString("X2") + ttq.Substring(2);
		}

		// Short meaning of a status word, from the full table (Screens > Status Words).
		public static string SwText(string sw) => sw == "9000" ? "OK" : StatusWords.Short(sw);

		private static string Ascii(string hex)
		{
			try { return Encoding.ASCII.GetString(HexUtil.Bytes(hex)).Trim(); } catch { return hex; }
		}
	}

	public sealed class CardReadException : Exception
	{
		public CardReadResult Partial { get; }
		public CardReadException(string message, CardReadResult partial) : base(message)
		{
			Partial = partial;
			// A read the card stopped is a failed read: the stages so far and the
			// step that stopped it, failed, so no report of it can read PASS.
			if (partial.Stages.Any(st => st.Status == StageStatus.Fail)) return;
			bool Has(string n) => partial.Stages.Any(st => st.Name == n);
			if (partial.Atr.Length > 0 && !Has("Reset and ATR")) partial.Stage("Reset and ATR", StageStatus.Info, $"ATR {partial.Atr}", "RESET");
			if (partial.Aid.Length > 0 && !Has("Application selection"))
				partial.Stage("Application selection", StageStatus.Pass, $"{partial.Interface}: {partial.Aid}{(partial.Label.Length > 0 ? " (" + partial.Label + ")" : "")}", "APPLICATION SELECTION");
			string m = message.ToUpperInvariant();
			var (name, section) = m.Contains("GET PROCESSING OPTIONS") ? ("GPO and records", "GET PROCESSING OPTIONS")
				: m.Contains("READ RECORD") ? ("GPO and records", "READ RECORDS")
				: m.Contains("SECOND GENERATE AC") ? ("Second GENERATE AC", (string?)null)
				: m.Contains("GENERATE AC") ? ("First GENERATE AC", null)
				: m.Contains("SELECT") ? ("Application selection", "APPLICATION SELECTION")
				: ("Card read", null);
			partial.Stages.RemoveAll(st => st.Name == name);
			partial.Stage(name, StageStatus.Fail, "Read stopped: " + message, section);
		}
	}

	// Minimal BER-TLV walker for the reader (the full parser is for DGI data).
	public static class Ber
	{
		public static string Make(string tag, string value) => tag + HexUtil.BerLength(value.Length / 2) + value;

		// Content of a 6F FCI template, or the data unchanged when it is not one.
		public static string Inner6F(string hex) => hex.StartsWith("6F", StringComparison.OrdinalIgnoreCase) ? Find(hex, "6F") ?? hex : hex;

		public static string? Find(string hex, string tag) => All(hex, tag).FirstOrDefault();

		public static IEnumerable<string> All(string hex, string tag)
		{
			foreach (var (t, v) in Walk(hex))
				if (t.Equals(tag, StringComparison.OrdinalIgnoreCase)) yield return v;
		}

		public static IEnumerable<(string Tag, string Value)> Walk(string hex)
		{
			int i = 0;
			while (i + 2 <= hex.Length)
			{
				if (hex.Substring(i, 2) is "00" or "FF") { i += 2; continue; }   // padding
				string tag = hex.Substring(i, 2); i += 2;
				if ((Convert.ToInt32(tag, 16) & 0x1F) == 0x1F)
					while (i + 2 <= hex.Length) { tag += hex.Substring(i, 2); i += 2; if ((Convert.ToInt32(tag.Substring(tag.Length - 2), 16) & 0x80) == 0) break; }
				if (i + 2 > hex.Length) yield break;
				int len = Convert.ToInt32(hex.Substring(i, 2), 16); i += 2;
				if (len >= 0x80)
				{
					int n = len & 0x7F;
					if (i + n * 2 > hex.Length) yield break;
					len = Convert.ToInt32(hex.Substring(i, n * 2), 16); i += n * 2;
				}
				if (i + len * 2 > hex.Length) yield break;
				yield return (tag.ToUpperInvariant(), hex.Substring(i, len * 2));
				i += len * 2;
			}
		}
	}
}
