using System.Text;

using AcResponse = TLV_Parser.EmvCardReader.AcResponse;

namespace TLV_Parser
{
	public enum ArpcChoice { Auto, Method1, Method2 }
	public enum ScriptChoice { None, PinUnblock, ApplicationUnblock }

	public sealed class LiveTransactionOptions
	{
		public string ImkAc = "", ImkSmi = "", ImkSmc = "";
		public ArpcChoice Arpc = ArpcChoice.Auto;
		public ScriptChoice Script = ScriptChoice.None;
		public string Arc = "00";                // issuer response for ARPC method 1 (ASCII, EMV / Visa)
		public string MChipResponseCode = "0010";   // ARPC response code for M/Chip cards (binary; 0010 = approved)
		public Func<LiveTransactionResult, string?>? Authorise;   // the issuer's decision on a verified ARQC: the response code for the ARPC (null: approve)
		public string Csu = "08800000";          // "issuer approves" for ARPC method 2 (as MI Tool sends it)
		public int MacBytes = 8;
		public bool Cda = true;                  // request CDA when the AIP allows it and the ICC key was recovered
		public string OfflinePin = "";           // typed for offline PIN CVM rules; empty = asked during the run (AskPin), else "PIN not entered"
		public bool AskPin = true;
		public Action<string, LiveTransactionOptions>? KeysFor;
		// No IMK-AC for the card: run as a terminal whose host is unreachable
		// (no cryptogram validation; an ARQC is completed "unable to go online").
		public bool HostOfflineWithoutKeys;   // (PAN, these options): fills the issuer keys once the card is read, as a terminal's host would by BIN               // ask for the PIN when an offline PIN rule applies and none was typed (false: the operator chose no PIN)
		public EmvCrypto.ScriptMacOrder ScriptMacOrder = EmvCrypto.ScriptMacOrder.Emv;   // issuer script MAC input order
		public OdaChoice Oda = OdaChoice.Auto;   // which offline data authentication to run; Auto = whatever the AIP offers
		public int? PreviousAtc;                 // ATC of the previous transaction on this card, to check it advanced
		public FirstAcChoice FirstAc = FirstAcChoice.TerminalDecision;
		public ScriptTiming ScriptTiming = ScriptTiming.AfterFinalAc;
		public bool IssuerAuthentication = true;  // send the ARPC (EXTERNAL AUTHENTICATE or tag 91) before the second GENERATE AC
		public bool SecondGenerateAc = true;      // false: stop after the first GENERATE AC and its validation
		public MagstripeInput? Magstripe;         // stripe data typed by the operator for the magnetic-stripe test cases
		public string Cvk = "";                   // card verification key (32 hex) for the CVV / CVC tests
		public int? ChipCvvOffset;                // 0-based position (0 = first digit) of the iCVV in the chip's track 2 discretionary data (key profile's CVC offset)
		public string Pvk = "", PvvPin = "";      // PIN verification key and the card's PIN, for the PVV tests (the PIN never reaches the report)
		public string Cvv2 = "";                  // the CVV2 / CVC2 printed on the card, for the CVV2 test
	}

	// Track 1 and track 2 as read from the magnetic stripe, and where the
	// CVV sits in the discretionary data (0-based: 0 = first digit), for the MagStripe checks.
	public sealed class MagstripeInput
	{
		public string Track1 = "", Track2 = "";
		public int? Track1Offset, Track2Offset;   // 0-based position (0 = first digit) of the 3-digit CVV in each track's discretionary data
	}

	public enum FirstAcChoice { TerminalDecision, Arqc, Tc, Aac, ArqcUnableToGoOnline }
	public enum OdaChoice { Auto, DdaAndCda, DdaOnly, CdaOnly, None }
	public enum ScriptTiming { AfterFinalAc, BeforeFinalAc }

	public sealed class LiveTransactionResult
	{
		public CardReadResult Read = new();
		public readonly List<string> Summary = new();
		public string Method = "";               // cryptogram method + MAC input that verified
		public string Cid1 = "", Cid2 = "", Atc = "", Arqc = "", Iad1 = "", Tc = "", Iad2 = "";
		public bool CdaRequested, CdaVerified1, CdaVerified2;
		public bool ArqcVerified, IssuerAuthSent, TcVerified, ScriptSent, ScriptAccepted, NoIssuerKeys;
		public bool Completed;                   // the flow ran to its natural end
		public string Tvr1 = "", CvmResults = ""; // 95 and 9F34 as sent with the first GENERATE AC (for DE 55)
		public string IssuerAuthData = "";       // tag 91 the host returned (ARPC || ARC / CSU)
		public string Script = "", ScriptTag = ""; // issuer script command and its template (71 / 72)
		public bool OdaOnly;                     // an offline-data-authentication run: certificates, DDA, CDA, nothing else
	}

	// A real transaction on a real card, the way a terminal and its issuer
	// host run it: the read (SELECT, log, GPO, records, offline data
	// authentication), first GENERATE AC with CDA, cryptogram validation
	// with the typed IMK-AC, ARPC and issuer authentication, second GENERATE
	// AC with CDA, and optionally one issuer script under the IMK-SMI. The
	// ATC moves on; nothing else on the card changes unless a script is sent.
	public static class LiveTransaction
	{
		public static LiveTransactionResult Run(ICardTransport card, ReadOptions readOpt, LiveTransactionOptions keys, TagCatalog? catalog = null)
		{
			catalog ??= TagCatalog.Current;
			readOpt.Ttq = EmvCardReader.TtqWithOda(readOpt.Ttq, false);   // a transaction never asks for fDDA; it belongs to the ODA-only run (first GENERATE AC unticked)
			var result = new LiveTransactionResult();
			try { return RunCore(card, readOpt, keys, catalog, result); }
			finally { if (result.Read.Image != null) EmvCardReader.RunChecks(result.Read, result, catalog, keys); }
		}

		private static LiveTransactionResult RunCore(ICardTransport card, ReadOptions readOpt, LiveTransactionOptions keys, TagCatalog catalog, LiveTransactionResult result)
		{
			var r = EmvCardReader.Read(card, readOpt, catalog);
			result.Read = r;
			var img = r.Image ?? throw new CardReadException("The card data could not be built into an image; no transaction.", r);
			string pan = img.PanDigits ?? throw new CardReadException("No PAN (5A) in the records; the issuer keys cannot be derived.", r);
			string psn = img.Psn ?? "00";
			keys.KeysFor?.Invoke(pan, keys);
			bool noKeys = keys.ImkAc.Length == 0 && keys.HostOfflineWithoutKeys;
			result.NoIssuerKeys = noKeys;
			if (!noKeys && keys.ImkAc.Length is not (32 or 48)) throw new CardReadException("IMK-AC must be 32 or 48 hex characters.", r);
			string aip = r.AipFor(img);

			// EMV-mode contactless: the GPO already carried the cryptogram, so the
			// transaction is complete as far as the card is concerned (no CDOL needed).
			if (r.GpoAc != null) return CompleteContactless(r, result, readOpt, keys, img, aip, pan, psn);

			string? cdol1 = img.First("8C");
			if (cdol1 == null) throw new CardReadException("No CDOL1 (8C) in the records; GENERATE AC cannot be built.", r);
			string cdol2 = img.First("8D") ?? "";

			// ── Offline data authentication choice ───────────────────────
			bool aipCda = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x01) != 0;
			bool aipDda = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x20) != 0;
			bool wantCda = keys.Cda && keys.Oda is OdaChoice.Auto or OdaChoice.DdaAndCda or OdaChoice.CdaOnly;
			bool wantDda = keys.Oda is OdaChoice.Auto or OdaChoice.DdaAndCda or OdaChoice.DdaOnly;
			bool cda = wantCda && aipCda && r.IccKey != null;
			if (!wantCda && aipCda) r.Trace.Add("CDA not requested (offline data authentication choice).");
			result.CdaRequested = cda;
			// DDA runs whenever the card offers it (INTERNAL AUTHENTICATE); CDA on
			// top of it when the AIP allows and the ICC key is known.
			if (wantDda && aipDda && r.IccKey != null) EmvCardReader.DynamicDataAuthentication(card, r, readOpt);
			else if (wantDda && aipDda) r.Trace.Add("AIP offers DDA but the ICC key was not recovered (no CA key): INTERNAL AUTHENTICATE skipped.");
			else if (aipDda) r.Trace.Add("DDA not requested (offline data authentication choice).");

			// ── Cardholder verification, then the terminal's decision ────
			var cvm = EmvCardReader.CardholderVerification(card, r, readOpt, keys.OfflinePin);
			r.Stage("Cardholder verification", cvm.Status, cvm.Summary + $" (CVM results 9F34 {cvm.Results})", "CARDHOLDER VERIFICATION");
			string decision = EmvCardReader.TerminalActionAnalysis(r, readOpt, addStage: false);
			r.TerminalDecision = decision;
			string requested = keys.FirstAc switch { FirstAcChoice.Arqc or FirstAcChoice.ArqcUnableToGoOnline => "ARQC", FirstAcChoice.Tc => "TC", FirstAcChoice.Aac => "AAC", _ => decision };
			var terminalData = new Dictionary<string, string> { ["95"] = r.Tvr, ["9F34"] = cvm.Results };
			foreach (var (k, v) in readOpt.Terminal) if (k is "95" or "9F34") terminalData[k] = v;   // typed terminal data still wins
			result.Tvr1 = terminalData["95"]; result.CvmResults = terminalData["9F34"];

			// ── First GENERATE AC ────────────────────────────────────────
			r.Section(cda ? "FIRST GENERATE AC — CDA" : "FIRST GENERATE AC");
			r.Trace.Add($"Terminal action analysis: TVR {r.Tvr} → {decision}" + (requested != decision ? $"; overridden to {requested}" : ""));
			if (keys.Cda && aipCda && r.IccKey == null) r.Trace.Add("AIP offers CDA but the ICC key was not recovered (no CA key): requested without CDA.");
			string data1 = EmvCardReader.FillDol(cdol1, readOpt, r.Un, r, terminalData);
			int reqBits = requested switch { "TC" => 0x40, "AAC" => 0x00, _ => 0x80 };
			int p1 = reqBits | (cda && requested != "AAC" ? 0x10 : 0);
			var (resp1, sw1) = EmvCardReader.Send(card, r, $"GENERATE AC ({requested}{(cda && requested != "AAC" ? " + CDA" : "")})", $"80AE{p1:X2}00" + (data1.Length / 2).ToString("X2") + data1 + "00");
			r.GenAcRaw = resp1; r.GenAcRequest = requested;
			string stage1 = cda ? "FIRST GENERATE AC — CDA" : "FIRST GENERATE AC";
			if (sw1 != "9000")
			{
				r.Stage("First GENERATE AC", StageStatus.Fail, $"Refused with {sw1} ({EmvCardReader.SwText(sw1)})", stage1);
				throw new CardReadException($"First GENERATE AC failed with {sw1} ({EmvCardReader.SwText(sw1)}).", r);
			}
			var ac1 = ParseAc(resp1, r);
			if (ac1.Sdad.Length > 0)
			{
				string hashCode = EmvCertificates.TransactionDataHashCode(r.PdolData, data1, ac1.TlvsWithoutSdad);
				var sd = EmvCertificates.VerifySdad(r.IccKey!, ac1.Sdad, r.Un, hashCode);
				r.Trace.Add($"[Signed dynamic application data 9F4B] {(sd.Verified ? "VERIFIED" : "FAILED")}");
				r.Trace.AddRange(sd.Lines.Select(l => "  " + l));
				r.Trace.AddRange(sd.Problems.Select(p => "  ! " + p));
				r.Trace.Add($"  hash code input: PDOL data {r.PdolData} | CDOL1 data {data1} | response {ac1.TlvsWithoutSdad}");
				result.CdaVerified1 = sd.Verified;
				ac1 = ac1 with { Ac = sd.Ac, Cid = sd.Cid.Length > 0 ? sd.Cid : ac1.Cid };
				result.Summary.Add(sd.Verified ? "CDA passed on the first GENERATE AC: SDAD recovered with the ICC key, hash and transaction data hash code match." : "CDA FAILED on the first GENERATE AC: " + string.Join(" ", sd.Problems));
			}
			result.Cid1 = ac1.Cid; result.Atc = ac1.Atc; result.Arqc = ac1.Ac; result.Iad1 = ac1.Iad;
			result.Summary.Add($"First GENERATE AC: CID {ac1.Cid} ({CidName(ac1.Cid)}), ATC {ac1.Atc}, AC {ac1.Ac}, IAD {ac1.Iad}");
			DecodeIad(ac1.Iad, img.SchemeName, r);

			// Card action analysis: what the card did with the request, and the ATC.
			string got = CidName(ac1.Cid);
			string cardAction = got == requested ? $"card agreed ({got})"
				: requested == "TC" && got == "ARQC" ? "card forced the transaction online (TC requested, ARQC returned)"
				: got == "AAC" ? $"card declined ({requested} requested, AAC returned)"
				: $"card answered {got} to a {requested} request";
			r.Trace.Add($"Card action analysis: {cardAction}");
			// ATC: GET DATA ran after GPO, where most cards already incremented
			// it, so the response ATC must equal that value, or be one more for
			// cards that increment at GENERATE AC. Anything else is a fault.
			// Across runs, the previous transaction's ATC must be lower.
			string? atcBefore = r.Data.TryGetValue("9F36", out var atcB) ? atcB : null;
			int atcNow = Convert.ToInt32(ac1.Atc, 16);
			bool atcOk = atcBefore == null || atcNow - Convert.ToInt32(atcBefore, 16) is 0 or 1;
			string atcNote = atcBefore == null ? $"ATC {ac1.Atc} (no GET DATA value to compare with)"
				: $"ATC {ac1.Atc} in the response, {atcBefore} from GET DATA after GPO: {(atcOk ? "consistent" : "INCONSISTENT")}";
			if (keys.PreviousAtc is { } prev)
			{
				bool advanced = atcNow > prev;
				atcOk &= advanced;
				atcNote += $"; previous run ended at ATC {prev:X4}: {(advanced ? "advanced" : "NOT advanced")}";
			}
			r.Trace.Add(atcNote);
			r.Stage("First GENERATE AC" + (cda ? " with CDA" : ""),
				ac1.Sdad.Length > 0 && !result.CdaVerified1 ? StageStatus.Fail : !atcOk ? StageStatus.Fail : got == "AAC" && requested != "AAC" ? StageStatus.Fail : StageStatus.Pass,   // an offline decline fails the card
				$"Requested {requested}, card returned {got} (CID {ac1.Cid}), ATC {ac1.Atc}, AC {ac1.Ac}" +
				(ac1.Sdad.Length > 0 ? (result.CdaVerified1 ? "; CDA passed" : "; CDA FAILED") : "; no CDA") +
				(!atcOk ? "; ATC problem: " + atcNote : "") +
				(got != requested ? "; " + cardAction : ""), stage1);

			if (noKeys) return UnableToGoOnline(card, r, result, readOpt, img, ac1, cdol2, data1, terminalData, cda);

			// ── Application cryptogram validation ────────────────────────
			r.Section("APPLICATION CRYPTOGRAM VALIDATION");
			string mkAc;
			try { mkAc = EmvCrypto.DeriveMasterKey(pan, psn, keys.ImkAc); }
			catch (System.Security.Cryptography.CryptographicException ex) { throw new CardReadException("IMK-AC cannot be used: " + ex.Message, r); }
			string y = EmvCrypto.DerivationInput(pan, psn);
			r.Trace.Add($"IMK-AC {keys.ImkAc}");
			r.Trace.Add($"PAN||PSN → Y1 {y}, Y2 {HexUtil.Hex(EmvCrypto.Xor(HexUtil.Bytes(y), Enumerable.Repeat((byte)0xFF, 8).ToArray()))} (inverted)");
			r.Trace.Add($"MK-AC = 3DES(IMK)[Y1] || 3DES(IMK)[Y2], odd parity = {mkAc}  (KCV {EmvCrypto.Kcv(mkAc)})");

			var primary = MethodFor(img.SchemeName, ac1.Iad);
			var dol1 = new DolInput(cdol1, data1);
			var match = Verify(primary, mkAc, ac1, r.Un, dol1, null, aip, r);
			result.ArqcVerified = match != null;
			if (match == null)
			{
				result.Summary.Add("Cryptogram NOT verified with the typed IMK-AC under any method: the card's UDK-AC does not derive from this IMK, or the PAN/PSN differ.");
				r.Stage("Cryptogram validation", StageStatus.Fail, $"{CidName(ac1.Cid)} {ac1.Ac} does not verify with the typed IMK-AC under any method", "APPLICATION CRYPTOGRAM VALIDATION");
				r.Stage("Issuer authentication", StageStatus.NotRun, "Not attempted: the cryptogram did not verify, so no ARPC can be built");
				r.Stage("Second GENERATE AC", StageStatus.NotRun, "Not attempted");
				result.Completed = true;
				return result;
			}
			var m = match.Value.Method;
			result.Method = $"{EmvCrypto.MethodName(m)}, MAC over CDOL1 + AIP + ATC + {match.Value.Tail}";
			result.Summary.Add($"Cryptogram verified: {result.Method}" + (m != primary ? "  (not the scheme default; the card follows this one)" : ""));
			r.Stage("Cryptogram validation", StageStatus.Pass, $"{CidName(ac1.Cid)} verified: {result.Method}", "APPLICATION CRYPTOGRAM VALIDATION");
			string sk = EmvCrypto.AcKey(m, mkAc, ac1.Atc, r.Un);
			if (m != EmvCrypto.AcMethod.VisaCvn10)
				r.Trace.Add($"SK-AC for ATC {ac1.Atc}{(m == EmvCrypto.AcMethod.MChip ? " and UN " + r.Un : "")} = {sk}");

			if (ac1.Cid.StartsWith("4"))   // TC offline: nothing more to authorise
			{
				result.Tc = ac1.Ac; result.TcVerified = true; result.Completed = true;
				result.Summary.Add("The card approved offline (TC on the first GENERATE AC); no issuer authentication or second GENERATE AC.");
				r.Stage("Issuer authentication", StageStatus.NotRun, "Not needed: the card approved offline with a TC");
				r.Stage("Second GENERATE AC", StageStatus.NotRun, "Not needed: the card approved offline with a TC");
				return result;
			}
			if (!ac1.Cid.StartsWith("8"))
			{
				result.Completed = true;
				result.Summary.Add($"The card declined offline (CID {ac1.Cid}); the transaction ends here.");
				r.Stage("Issuer authentication", StageStatus.NotRun, "Not applicable: the card declined offline");
				r.Stage("Second GENERATE AC", StageStatus.NotRun, "Not applicable: the card declined offline");
				return result;
			}

			// ── The issuer's authorisation: its response code goes into the ARPC ─
			if (keys.Authorise?.Invoke(result) is { Length: 2 } issuerRc) keys.Arc = issuerRc;
			bool hostDeclined = keys.Arc is not ("00" or "10" or "11");

			if (!keys.SecondGenerateAc)
			{
				result.Summary.Add("Stopped after the first GENERATE AC, as planned: no issuer authentication, no second GENERATE AC.");
				r.Stage("Issuer authentication", StageStatus.NotRun, "Not requested in the transaction plan");
				r.Stage("Second GENERATE AC", StageStatus.NotRun, "Not requested in the transaction plan");
				result.Completed = true;
				return result;
			}

			// ── Unable to go online: no issuer data, default action codes ─
			if (keys.FirstAc == FirstAcChoice.ArqcUnableToGoOnline)
			{
				r.Section("UNABLE TO GO ONLINE");
				string fallback = r.DefaultDecision;
				r.Trace.Add($"No authorisation response: IAC-Default / TAC-Default say {fallback}");
				r.Stage("Issuer authentication", StageStatus.NotRun, "Unable to go online: no ARPC available");
				if (keys.ScriptTiming == ScriptTiming.BeforeFinalAc && keys.Script != ScriptChoice.None)
					r.Trace.Add("Script before the final GENERATE AC skipped: no issuer response to carry it.");
				string dataU = EmvCardReader.FillDol(cdol2, readOpt, r.Un, r, new Dictionary<string, string>(terminalData) { ["8A"] = HexUtil.Hex(Encoding.ASCII.GetBytes("Z3")) });
				int pU = fallback == "TC" ? 0x40 : 0x00;
				var (respU, swU) = EmvCardReader.Send(card, r, $"GENERATE AC ({fallback}, unable to go online)", $"80AE{pU | (cda ? 0x10 : 0):X2}00" + (dataU.Length / 2).ToString("X2") + dataU + "00");
				if (swU != "9000") { r.Stage("Second GENERATE AC", StageStatus.Fail, $"Refused with {swU} ({EmvCardReader.SwText(swU)})", "UNABLE TO GO ONLINE"); return result; }
				var acU = ParseAc(respU, r);
				if (acU.Sdad.Length > 0)
				{
					var sd = EmvCertificates.VerifySdad(r.IccKey!, acU.Sdad, r.Un, EmvCertificates.TransactionDataHashCode(r.PdolData, data1 + dataU, acU.TlvsWithoutSdad));
					result.CdaVerified2 = sd.Verified; acU = acU with { Ac = sd.Ac, Cid = sd.Cid.Length > 0 ? sd.Cid : acU.Cid };
				}
				result.Cid2 = acU.Cid; result.Tc = acU.Ac; result.Iad2 = acU.Iad;
				DecodeIad(acU.Iad, img.SchemeName, r);
				var matchU = Verify(m, mkAc, acU, r.Un, new DolInput(cdol2, dataU), dol1, aip, r, match.Value.Tail);
				result.TcVerified = matchU != null;
				result.Summary.Add($"Unable to go online: second GENERATE AC returned {CidName(acU.Cid)}, {(matchU != null ? "verified" : "NOT verified")} by the host; default action {fallback}");
				bool okU = CidName(acU.Cid) == fallback && matchU != null;
				r.Stage("Second GENERATE AC (unable to go online)", okU ? StageStatus.Pass : StageStatus.Fail,
					$"Default action {fallback}, card returned {CidName(acU.Cid)}; {(matchU != null ? "verified by the host" : "NOT verified")}", "UNABLE TO GO ONLINE");
				result.Completed = true;
				return result;
			}

			// ── ARPC and issuer authentication ───────────────────────────
			r.Section("ISSUER AUTHENTICATION");
			var overrides = new Dictionary<string, string>(terminalData) { ["8A"] = HexUtil.Hex(Encoding.ASCII.GetBytes(keys.Arc)) };
			if (!keys.IssuerAuthentication)
			{
				r.Trace.Add("Issuer authentication left out of this run as planned: no ARPC is computed or sent; the second GENERATE AC carries no tag 91.");
				result.Summary.Add("No issuer authentication, as planned: the card will judge the second GENERATE AC without an ARPC (usually an AAC).");
				r.Stage("Issuer authentication", StageStatus.NotRun, "Not requested in the transaction plan: no ARPC sent", "ISSUER AUTHENTICATION");
			}
			else
			{
			bool method2 = keys.Arpc switch { ArpcChoice.Method1 => false, ArpcChoice.Method2 => true, _ => m is EmvCrypto.AcMethod.VisaCvn18 or EmvCrypto.AcMethod.EmvCsk };
			// Method 1 response code: EMV and Visa use the 2-character ASCII ARC
			// ("00" → 3030); M/Chip uses a 2-byte binary ARPC response code
			// (0010 = approved), and the card sees the same bytes it was MACed with.
			bool mchip = m == EmvCrypto.AcMethod.MChip;
			string rcHex = mchip ? (hostDeclined ? "0000" : keys.MChipResponseCode) : HexUtil.Hex(Encoding.ASCII.GetBytes(keys.Arc));
			// CSU byte 2 bit 8 "issuer approves": cleared when the issuer declines.
			string csu = hostDeclined && keys.Csu.Length == 8 ? keys.Csu.Substring(0, 2) + (Convert.ToInt32(keys.Csu.Substring(2, 2), 16) & 0x7F).ToString("X2") + keys.Csu.Substring(4) : keys.Csu;
			string authData = method2
				? EmvCrypto.ArpcMethod2(sk, ac1.Ac, csu) + csu
				: mchip ? MChipArpc(mkAc, sk, ac1.Ac, rcHex) + rcHex
				: EmvCrypto.ArpcMethod1Hex(sk, ac1.Ac, rcHex) + rcHex;
			r.Trace.Add(method2
				? $"ARPC method 2: MAC(SK-AC)[ARQC {ac1.Ac} || CSU {csu}] (4 bytes) || CSU = {authData}"
				: mchip ? $"ARPC (M/Chip): 3DES(MK-AC {mkAc})[ARQC xor ARPC response code {rcHex}] || {rcHex} = {authData}"
				: $"ARPC method 1: 3DES(SK-AC {sk})[ARQC xor ARC {rcHex}] || {rcHex} = {authData}");
			result.IssuerAuthData = authData;
			result.Summary.Add($"ARPC method {(method2 ? "2 (CSU " + csu + ")" : "1 (" + (mchip ? "ARPC response code " + rcHex : "ARC " + keys.Arc) + ")")}: issuer authentication data {authData}");

			bool aipExtAuth = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x04) != 0;
			if (aipExtAuth)
			{
				var (_, swEa) = EmvCardReader.Send(card, r, "EXTERNAL AUTHENTICATE", "00820000" + (authData.Length / 2).ToString("X2") + authData);
				result.IssuerAuthSent = swEa == "9000";
				result.Summary.Add(swEa == "9000" ? "EXTERNAL AUTHENTICATE accepted (9000)." : $"EXTERNAL AUTHENTICATE returned {swEa} ({EmvCardReader.SwText(swEa)}).");
			}
			else if (cdol2.Contains("91", StringComparison.OrdinalIgnoreCase))
			{
				overrides["91"] = authData;
				result.IssuerAuthSent = true;
				result.Summary.Add("AIP has no EXTERNAL AUTHENTICATE support: issuer authentication data goes in tag 91 of CDOL2.");
			}
			else result.Summary.Add("Neither EXTERNAL AUTHENTICATE (AIP) nor tag 91 (CDOL2) available: second GENERATE AC without issuer authentication.");
			r.Stage("Issuer authentication",
				aipExtAuth ? (result.IssuerAuthSent ? StageStatus.Pass : StageStatus.Fail) : result.IssuerAuthSent ? StageStatus.Info : StageStatus.Warn,
				aipExtAuth ? (result.IssuerAuthSent ? $"EXTERNAL AUTHENTICATE accepted; ARPC method {(method2 ? "2" : "1")}" : "EXTERNAL AUTHENTICATE refused: the card rejected the ARPC")
				: result.IssuerAuthSent ? $"ARPC method {(method2 ? "2" : "1")} passed in tag 91 with CDOL2; the card judges it on the second GENERATE AC"
				: "No path for issuer authentication on this card", "ISSUER AUTHENTICATION");
			}

			// ── Script before the final GENERATE AC (tag 71) ─────────────
			if (keys.Script != ScriptChoice.None && keys.ScriptTiming == ScriptTiming.BeforeFinalAc)
				SendScript(card, r, result, keys, pan, psn, ac1, "before final GENERATE AC");
			overrides["95"] = readOpt.Terminal.TryGetValue("95", out var tvrTyped) ? tvrTyped : r.Tvr;   // TVR may have gained script bits

			// ── Second GENERATE AC ───────────────────────────────────────
			r.Section(cda ? "SECOND GENERATE AC — CDA" : "SECOND GENERATE AC");
			string data2 = EmvCardReader.FillDol(cdol2, readOpt, r.Un, r, overrides);
			// The issuer declined: the terminal asks for an AAC (no CDA on an AAC).
			int p2 = hostDeclined ? 0x00 : 0x40 | (cda ? 0x10 : 0);
			if (hostDeclined) r.Trace.Add($"The issuer declined (response code {keys.Arc}): the terminal requests an AAC.");
			var (resp2, sw2) = EmvCardReader.Send(card, r, hostDeclined ? "GENERATE AC (AAC, issuer declined)" : $"GENERATE AC (TC{(cda ? " + CDA" : "")})", $"80AE{p2:X2}00" + (data2.Length / 2).ToString("X2") + data2 + "00");
			string stage2 = cda ? "SECOND GENERATE AC — CDA" : "SECOND GENERATE AC";
			if (sw2 != "9000")
			{
				result.Summary.Add($"Second GENERATE AC failed with {sw2} ({EmvCardReader.SwText(sw2)}).");
				r.Stage("Second GENERATE AC", StageStatus.Fail, $"Refused with {sw2} ({EmvCardReader.SwText(sw2)})", stage2);
				return result;
			}
			var ac2 = ParseAc(resp2, r);
			if (ac2.Sdad.Length > 0)
			{
				string hashCode = EmvCertificates.TransactionDataHashCode(r.PdolData, data1 + data2, ac2.TlvsWithoutSdad);
				var sd = EmvCertificates.VerifySdad(r.IccKey!, ac2.Sdad, r.Un, hashCode);
				r.Trace.Add($"[Signed dynamic application data 9F4B] {(sd.Verified ? "VERIFIED" : "FAILED")}");
				r.Trace.AddRange(sd.Lines.Select(l => "  " + l));
				r.Trace.AddRange(sd.Problems.Select(p => "  ! " + p));
				result.CdaVerified2 = sd.Verified;
				ac2 = ac2 with { Ac = sd.Ac, Cid = sd.Cid.Length > 0 ? sd.Cid : ac2.Cid };
				result.Summary.Add(sd.Verified ? "CDA passed on the second GENERATE AC." : "CDA FAILED on the second GENERATE AC: " + string.Join(" ", sd.Problems));
			}
			result.Cid2 = ac2.Cid; result.Tc = ac2.Ac; result.Iad2 = ac2.Iad;
			result.Summary.Add($"Second GENERATE AC: CID {ac2.Cid} ({CidName(ac2.Cid)}), ATC {ac2.Atc}, AC {ac2.Ac}, IAD {ac2.Iad}");
			DecodeIad(ac2.Iad, img.SchemeName, r);
			var match2 = Verify(m, mkAc, ac2, r.Un, new DolInput(cdol2, data2), dol1, aip, r, match.Value.Tail);
			result.TcVerified = match2 != null;
			result.Summary.Add(match2 != null ? $"{CidName(ac2.Cid)} verified by the host." : $"{CidName(ac2.Cid)} NOT verified by the host.");
			if (hostDeclined)
			{
				bool aacOk = ac2.Cid.StartsWith("0") && result.TcVerified;
				result.Summary.Add($"Issuer declined with {keys.Arc}: the card returned {CidName(ac2.Cid)} as asked.");
				r.Stage("Second GENERATE AC", aacOk ? StageStatus.Pass : StageStatus.Fail,
					$"Issuer declined ({keys.Arc}): AAC requested, card returned {CidName(ac2.Cid)} (CID {ac2.Cid}), AC {ac2.Ac}" + (match2 != null ? "; verified by the host" : "; NOT verified by the host"), stage2);
				result.Completed = true;
				return result;
			}
			if (!ac2.Cid.StartsWith("4"))
				result.Summary.Add("The card did not return a TC after issuer authentication: the ARPC was not accepted (wrong method, ARC/CSU, or IMK-AC) or the card's rules forced a decline.");
			bool tcOk = ac2.Cid.StartsWith("4") && result.TcVerified && (ac2.Sdad.Length == 0 || result.CdaVerified2);
			r.Stage("Second GENERATE AC" + (cda ? " with CDA" : ""), tcOk ? StageStatus.Pass : StageStatus.Fail,
				$"Card returned {CidName(ac2.Cid)} (CID {ac2.Cid}), AC {ac2.Ac}" +
				(match2 != null ? "; verified by the host" : "; NOT verified by the host") +
				(ac2.Sdad.Length > 0 ? (result.CdaVerified2 ? "; CDA passed" : "; CDA FAILED") : "") +
				(!ac2.Cid.StartsWith("4") ? "; the ARPC was not accepted or the card's rules declined" : ""), stage2);

			// ── Script after the final GENERATE AC (tag 72) ──────────────
			if (keys.Script != ScriptChoice.None && keys.ScriptTiming == ScriptTiming.AfterFinalAc)
				SendScript(card, r, result, keys, pan, psn, ac1, "after final GENERATE AC");
			if (keys.Script != ScriptChoice.None && keys.ScriptTiming == ScriptTiming.BeforeFinalAc && ac2.Iad.Length > 0)
			{
				var d = IadDecoder.Decode(ac2.Iad, img.SchemeName);
				var counter = d.CvrBits.FirstOrDefault(b => b.Contains("script", StringComparison.OrdinalIgnoreCase) && b.Contains(":"));
				if (counter != null) r.Trace.Add($"CVR after the script: {counter}");
			}
			if (keys.ImkSmc.Length is 32 or 48)
			{
				try { r.Trace.Add($"MK-SMC KCV {EmvCrypto.Kcv(EmvCrypto.DeriveMasterKey(pan, psn, keys.ImkSmc))} (only PIN CHANGE would use it; not sent)"); }
				catch (System.Security.Cryptography.CryptographicException) { r.Trace.Add("IMK-SMC is a weak DES key; ignored."); }
			}

			result.Completed = true;
			return result;
		}

		// One issuer script (tag 71 before, or 72 after, the final GENERATE AC),
		// MACed under the IMK-SMI session key of this transaction.
		private static void SendScript(ICardTransport card, CardReadResult r, LiveTransactionResult result, LiveTransactionOptions keys, string pan, string psn, AcResponse ac1, string when)
		{
			r.Section($"ISSUER SCRIPT ({when})");
			if (keys.ImkSmi.Length is not (32 or 48)) { result.Summary.Add("IMK-SMI must be 32 or 48 hex characters for a script; none sent."); r.Stage("Issuer script", StageStatus.NotRun, "IMK-SMI not usable"); return; }
			string mkSmi;
			try { mkSmi = EmvCrypto.DeriveMasterKey(pan, psn, keys.ImkSmi); }
			catch (System.Security.Cryptography.CryptographicException ex) { result.Summary.Add("IMK-SMI cannot be used: " + ex.Message + "; no script sent."); r.Stage("Issuer script", StageStatus.NotRun, "IMK-SMI is a weak DES key"); return; }
			string skMac = EmvCrypto.SessionKeyForScript(mkSmi, ac1.Ac);
			r.Trace.Add($"MK-SMI {mkSmi} (KCV {EmvCrypto.Kcv(mkSmi)}), SK-SMI from ARQC = {skMac}");
			string name = keys.Script == ScriptChoice.PinUnblock ? "PIN UNBLOCK" : "APPLICATION UNBLOCK";
			string ins = keys.Script == ScriptChoice.PinUnblock ? "24" : "18";
			string header = "84" + ins + "0000" + keys.MacBytes.ToString("X2");
			string macInput = EmvCrypto.ScriptMacInput(header, ac1.Atc, ac1.Ac, "", keys.ScriptMacOrder);
			string mac = EmvCrypto.Mac(skMac, macInput, true, keys.MacBytes);
			r.Trace.Add($"MAC input {EmvCrypto.ScriptMacOrderText(keys.ScriptMacOrder)}: header {header}, ATC {ac1.Atc}, ARQC {ac1.Ac} = {macInput} → {mac}");
			var (_, swS) = EmvCardReader.Send(card, r, $"SCRIPT {name} (tag {(when == "before final GENERATE AC" ? "71" : "72")})", header + mac);
			result.ScriptSent = true; result.Script = header + mac; result.ScriptTag = when == "before final GENERATE AC" ? "71" : "72";
			result.ScriptAccepted = swS == "9000";
			if (!result.ScriptAccepted) EmvCardReader.SetTvr(r, 5, when.StartsWith("before") ? EmvCardReader.Tvr5ScriptBefore : EmvCardReader.Tvr5ScriptAfter);
			result.Summary.Add(swS == "9000"
				? $"Script {name} ({when}) accepted: the MAC under the IMK-SMI session key is right."
				: $"Script {name} ({when}) returned {swS} ({EmvCardReader.SwText(swS)}): the card rejected the MAC or the command."
				  + (swS is "6982" or "6988" ? $" The MAC was computed over {EmvCrypto.ScriptMacOrderText(keys.ScriptMacOrder)}; if the IMK-SMI is right, run again with the other script MAC order." : ""));
			r.Stage($"Issuer script ({when})", result.ScriptAccepted ? StageStatus.Pass : StageStatus.Fail,
				$"{name} {(result.ScriptAccepted ? "accepted (9000)" : $"refused with {swS} ({EmvCardReader.SwText(swS)})")}", $"ISSUER SCRIPT ({when})");
		}

		// ── Pieces ───────────────────────────────────────────────────────
		// ── EMV-mode contactless (qVSDC and alike) ───────────────────────
		// The card decided at GPO and answered with CID, ATC, AC (or an fDDA
		// signature) and IAD. There is no GENERATE AC, no EXTERNAL
		// AUTHENTICATE and no second AC: the issuer sees the ARQC online after
		// the card has left the field. The host-side checks still apply.
		private static LiveTransactionResult CompleteContactless(CardReadResult r, LiveTransactionResult result, ReadOptions readOpt, LiveTransactionOptions keys, CardImage img, string aip, string pan, string psn)
		{
			var ac = r.GpoAc!;
			r.Section("CONTACTLESS COMPLETION (GPO)");
			r.Trace.Add("EMV-mode contactless: the GPO response is the first and only GENERATE AC.");

			// Cardholder verification comes from the CTQ, not a CVM list.
			string? ctq = img.First("9F6C");
			string cvmText = ctq is { Length: 4 } ? "CTQ 9F6C " + ctq + ": " + string.Join(", ", CtqText(ctq)) : "no CTQ (9F6C) in the records";
			r.Stage("Cardholder verification", StageStatus.Info, "Contactless: " + cvmText);
			r.Stage("Terminal action analysis", StageStatus.Info, $"Contactless: the card decided at GPO ({CidName(ac.Cid)}); TVR {r.Tvr}");

			// fDDA: the signature in 9F4B covers the terminal's dynamic data
			// (UN, amount, currency) and the card's 9F69.
			// fDDA is not part of a transaction run: a signature the card returns anyway is not verified.
			if (ac.Sdad.Length > 0) r.Trace.Add("9F4B in the GPO response: fDDA is not checked in a transaction run (run offline data authentication on its own to check it).");
			bool fdda = false;
			string acHex = ac.Ac;
			bool aipDdaCl = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x20) != 0;
			if (fdda && !aipDdaCl)
			{
				// EMV Contactless Book C-3 / VCPS: fDDA is performed only when the AIP
				// says the card supports DDA (byte 1 bit 6) and the reader asked for ODA
				// in the TTQ. A 9F4B returned by a card whose AIP has no DDA is ignored.
				r.Trace.Add($"9F4B present but AIP {aip} does not offer DDA: fDDA is not applicable to this card and is not verified (EMV Contactless Book C-3, ODA rules).");
				r.Stage("Dynamic data authentication (fDDA)", StageStatus.Info, $"Not applicable: AIP {aip} does not offer DDA, so the reader does not perform fDDA; the transaction is authorised online (the 9F4B the card returned is ignored).", "CONTACTLESS COMPLETION (GPO)");
			}
			else if (fdda)
			{
				if (r.IccKey == null) { r.Trace.Add("fDDA signature present but the ICC key was not recovered (no CA key): not verified."); result.CdaRequested = false; }
				else
				{
					var fd = VerifyFdda(r, img, readOpt, ac, out string keyNote);
					result.CdaRequested = true; result.CdaVerified1 = fd.Verified;
					r.Stage("Dynamic data authentication (fDDA)", fd.Verified ? StageStatus.Pass : StageStatus.Fail,
						fd.Verified ? $"fDDA passed: signature recovered with {keyNote}, ICC dynamic number {fd.IccDynamicNumber}" : FddaFailure(fd, keyNote), "CONTACTLESS COMPLETION (GPO)");
				}
			}
			result.Cid1 = ac.Cid; result.Atc = ac.Atc; result.Arqc = acHex; result.Iad1 = ac.Iad;
			result.Summary.Add($"GPO (contactless): CID {ac.Cid} ({CidName(ac.Cid)}), ATC {ac.Atc}, AC {acHex}, IAD {ac.Iad}");
			DecodeIad(ac.Iad, img.SchemeName, r);
			r.Stage("First GENERATE AC (in GPO)", acHex.Length == 16 ? (ac.Cid.StartsWith("0") ? StageStatus.Fail : StageStatus.Pass) : StageStatus.Fail,
				acHex.Length == 16 ? $"Card returned {CidName(ac.Cid)} (CID {ac.Cid}) in the GPO response, ATC {ac.Atc}, AC {acHex}" : "No application cryptogram (9F26) in the GPO response", "CONTACTLESS COMPLETION (GPO)");

			if (result.NoIssuerKeys)
			{
				r.Stage("Cryptogram validation", StageStatus.NotRun, "No issuer keys for this card: the host is unavailable, the cryptogram is not validated", "APPLICATION CRYPTOGRAM VALIDATION");
				r.Stage("Issuer authentication", StageStatus.NotRun, "Contactless EMV mode: the card has left the field; issuer authentication is not possible");
				if (ac.Cid.StartsWith("4")) result.Tc = acHex;
				result.Summary.Add("No issuer keys: host unavailable, cryptogram not validated.");
				result.Completed = true;
				return result;
			}

			// Host-side cryptogram validation over the PDOL data.
			r.Section("APPLICATION CRYPTOGRAM VALIDATION");
			string mkAc;
			try { mkAc = EmvCrypto.DeriveMasterKey(pan, psn, keys.ImkAc); }
			catch (System.Security.Cryptography.CryptographicException ex) { throw new CardReadException("IMK-AC cannot be used: " + ex.Message, r); }
			r.Trace.Add($"MK-AC from IMK-AC for PAN …{pan[^4..]} PSN {psn}: KCV {EmvCrypto.Kcv(mkAc)}");
			string pdol = img.First("9F38") ?? "";
			var primary = MethodFor(img.SchemeName, ac.Iad);
			var match = acHex.Length == 16 ? Verify(primary, mkAc, ac, r.Un, new DolInput(pdol, r.PdolData), null, aip, r) : null;
			result.ArqcVerified = match != null;
			if (match != null)
			{
				result.Method = $"{EmvCrypto.MethodName(match.Value.Method)}, MAC over PDOL data + AIP + ATC + {match.Value.Tail}";
				result.Summary.Add("Cryptogram verified: " + result.Method);
				r.Stage("Cryptogram validation", StageStatus.Pass, $"{CidName(ac.Cid)} verified: {result.Method}", "APPLICATION CRYPTOGRAM VALIDATION");
			}
			else
			{
				result.Summary.Add("Cryptogram NOT verified with the typed IMK-AC under any method.");
				r.Stage("Cryptogram validation", StageStatus.Fail, $"{CidName(ac.Cid)} {acHex} does not verify with the typed IMK-AC under any method", "APPLICATION CRYPTOGRAM VALIDATION");
			}
			r.Stage("Issuer authentication", StageStatus.NotRun, "Contactless EMV mode: the card has left the field; issuer authentication is not possible");
			r.Stage("Second GENERATE AC", StageStatus.NotRun, "Contactless EMV mode: the GPO response completes the card's part");
			if (ac.Cid.StartsWith("4")) { result.Tc = acHex; result.TcVerified = match != null; }
			result.Completed = true;
			return result;
		}

		// The terminal has no issuer keys, so no host: a TC or AAC stands; an
		// ARQC is completed with the default action (IAC/TAC-Default) and 8A "Z3".
		private static LiveTransactionResult UnableToGoOnline(ICardTransport card, CardReadResult r, LiveTransactionResult result, ReadOptions readOpt, CardImage img,
			AcResponse ac1, string cdol2, string data1, Dictionary<string, string> terminalData, bool cda)
		{
			r.Section("UNABLE TO GO ONLINE");
			r.Stage("Cryptogram validation", StageStatus.NotRun, "No issuer keys for this card's BIN: the host is unavailable, the cryptogram is not validated", "UNABLE TO GO ONLINE");
			result.Completed = true;
			if (ac1.Cid.StartsWith("4")) { result.Tc = ac1.Ac; result.Summary.Add("The card approved offline (TC); no host needed."); return result; }
			if (!ac1.Cid.StartsWith("8")) { result.Summary.Add($"The card declined offline (CID {ac1.Cid})."); return result; }
			string fallback = r.DefaultDecision;
			r.Trace.Add($"No issuer keys, so no authorisation response: IAC-Default / TAC-Default say {fallback}");
			r.Stage("Issuer authentication", StageStatus.NotRun, "Unable to go online: no ARPC available");
			string dataU = EmvCardReader.FillDol(cdol2, readOpt, r.Un, r, new Dictionary<string, string>(terminalData) { ["8A"] = HexUtil.Hex(Encoding.ASCII.GetBytes("Z3")) });
			int pU = fallback == "TC" ? 0x40 : 0x00;
			var (respU, swU) = EmvCardReader.Send(card, r, $"GENERATE AC ({fallback}, unable to go online)", $"80AE{pU | (cda ? 0x10 : 0):X2}00" + (dataU.Length / 2).ToString("X2") + dataU + "00");
			if (swU != "9000") { r.Stage("Second GENERATE AC", StageStatus.Fail, $"Refused with {swU} ({EmvCardReader.SwText(swU)})", "UNABLE TO GO ONLINE"); return result; }
			var acU = ParseAc(respU, r);
			if (acU.Sdad.Length > 0 && r.IccKey != null)
			{
				var sd = EmvCertificates.VerifySdad(r.IccKey, acU.Sdad, r.Un, EmvCertificates.TransactionDataHashCode(r.PdolData, data1 + dataU, acU.TlvsWithoutSdad));
				result.CdaVerified2 = sd.Verified; acU = acU with { Ac = sd.Ac, Cid = sd.Cid.Length > 0 ? sd.Cid : acU.Cid };
			}
			result.Cid2 = acU.Cid; result.Tc = acU.Ac; result.Iad2 = acU.Iad;
			DecodeIad(acU.Iad, img.SchemeName, r);
			result.Summary.Add($"Unable to go online: second GENERATE AC returned {CidName(acU.Cid)} (default action {fallback})");
			r.Stage("Second GENERATE AC (unable to go online)", StageStatus.Info, $"Default action {fallback}, card returned {CidName(acU.Cid)}", "UNABLE TO GO ONLINE");
			return result;
		}

		private static IEnumerable<string> CtqText(string ctq)
		{
			int b1 = Convert.ToInt32(ctq.Substring(0, 2), 16), b2 = Convert.ToInt32(ctq.Substring(2, 2), 16);
			if ((b1 & 0x80) != 0) yield return "online PIN required";
			if ((b1 & 0x40) != 0) yield return "signature required";
			if ((b1 & 0x20) != 0) yield return "go online if ODA fails and reader is online capable";
			if ((b1 & 0x10) != 0) yield return "switch interface if ODA fails";
			if ((b1 & 0x08) != 0) yield return "go online if application expired";
			if ((b1 & 0x04) != 0) yield return "switch interface for cash";
			if ((b1 & 0x02) != 0) yield return "switch interface for cashback";
			if ((b2 & 0x80) != 0) yield return "consumer device CVM performed";
			if ((b2 & 0x40) != 0) yield return "card supports issuer update processing at the POS";
			if ((b1 & 0xFE) == 0 && (b2 & 0xC0) == 0) yield return "no CVM required";
		}

		// ── Offline data authentication on its own ───────────────────────
		// Read the card, verify the certificates, run DDA (INTERNAL AUTHENTICATE)
		// and CDA (one GENERATE AC with CDA, ARQC requested) — and stop there.
		// No issuer keys are needed and no issuer authentication happens.
		public static LiveTransactionResult RunOda(ICardTransport card, ReadOptions readOpt, TagCatalog? catalog = null)
		{
			catalog ??= TagCatalog.Current;
			readOpt.Ttq = EmvCardReader.TtqWithOda(readOpt.Ttq, true);
			var result = new LiveTransactionResult { OdaOnly = true };
			try { return RunOdaCore(card, readOpt, catalog, result); }
			finally { if (result.Read.Image != null) EmvCardReader.RunChecks(result.Read, result, catalog, null); }
		}

		private static LiveTransactionResult RunOdaCore(ICardTransport card, ReadOptions readOpt, TagCatalog catalog, LiveTransactionResult result)
		{
			var r = EmvCardReader.Read(card, readOpt, catalog);
			result.Read = r;
			var img = r.Image ?? throw new CardReadException("The card data could not be built into an image; no ODA run.", r);
			string aip = r.AipFor(img);
			bool aipSda = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x40) != 0;
			bool aipDda = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x20) != 0;
			bool aipCda = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x01) != 0;
			r.Section("ODA PLAN");
			r.Trace.Add($"AIP {aip}: SDA {(aipSda ? "yes" : "no")}, DDA {(aipDda ? "yes" : "no")}, CDA {(aipCda ? "yes" : "no")}; ICC key {(r.IccKey != null ? "recovered" : "not recovered")}");

			if (r.GpoAc != null)
			{
				// Contactless EMV mode: only fDDA exists, and it already happened at GPO.
				var ac = r.GpoAc;
				bool aipDdaCl = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x20) != 0;
				if (ac.Sdad.Length > 0 && !aipDdaCl)
					r.Stage("Dynamic data authentication (fDDA)", StageStatus.Info, $"Not applicable: AIP {aip} does not offer DDA, so fDDA is not performed (EMV Contactless Book C-3); the 9F4B the card returned is ignored.", "ODA PLAN");
				else if (ac.Sdad.Length > 0 && r.IccKey != null)
				{
					var fd = VerifyFdda(r, img, readOpt, ac, out string keyNote);
					result.CdaRequested = true; result.CdaVerified1 = fd.Verified;
					r.Stage("Dynamic data authentication (fDDA)", fd.Verified ? StageStatus.Pass : StageStatus.Fail, fd.Verified ? $"fDDA signature in the GPO response verified with {keyNote}" : FddaFailure(fd, keyNote), "ODA PLAN");
				}
				else r.Stage("Dynamic data authentication (fDDA)", StageStatus.NotRun, ac.Sdad.Length == 0 ? "The GPO response carried no fDDA signature" : "ICC key not recovered");
				result.Completed = true;
				return result;
			}

			string noKey = NoIccKeyReason(r, img);
			if (aipDda) { if (r.IccKey != null) EmvCardReader.DynamicDataAuthentication(card, r, readOpt); else r.Stage("Dynamic data authentication", StageStatus.Warn, "AIP offers DDA but the ICC key was not recovered: " + noKey); }
			else r.Stage("Dynamic data authentication", StageStatus.NotRun, "AIP does not offer DDA (INTERNAL AUTHENTICATE not sent)");

			if (!aipCda) { r.Stage("Combined DDA/AC (CDA)", StageStatus.NotRun, "AIP does not offer CDA"); result.Completed = true; return result; }
			if (r.IccKey == null) { r.Stage("Combined DDA/AC (CDA)", StageStatus.Warn, "AIP offers CDA but the ICC key was not recovered: " + noKey); result.Completed = true; return result; }
			string? cdol1 = img.First("8C");
			if (cdol1 == null) { r.Stage("Combined DDA/AC (CDA)", StageStatus.Fail, "No CDOL1 (8C): GENERATE AC cannot be built"); result.Completed = true; return result; }

			r.Section("CDA — GENERATE AC");
			r.Trace.Add("One GENERATE AC with CDA, ARQC requested, only to obtain and verify the signed dynamic application data. The transaction is left there.");
			var terminalData = new Dictionary<string, string> { ["95"] = r.Tvr, ["9F34"] = "3F0000" };
			string data1 = EmvCardReader.FillDol(cdol1, readOpt, r.Un, r, terminalData);
			var (resp, sw) = EmvCardReader.Send(card, r, "GENERATE AC (ARQC + CDA)", "80AE9000" + (data1.Length / 2).ToString("X2") + data1 + "00");
			r.GenAcRaw = resp; r.GenAcRequest = "ARQC";
			if (sw != "9000") { r.Stage("Combined DDA/AC (CDA)", StageStatus.Fail, $"GENERATE AC refused with {sw} ({EmvCardReader.SwText(sw)})", "CDA — GENERATE AC"); result.Completed = true; return result; }
			var ac1 = EmvCardReader.ParseAc(resp, r);
			result.Cid1 = ac1.Cid; result.Atc = ac1.Atc; result.Iad1 = ac1.Iad;
			if (ac1.Sdad.Length == 0)
			{
				r.Stage("Combined DDA/AC (CDA)", StageStatus.Fail, $"The card answered without a signature (no 9F4B); CID {ac1.Cid}", "CDA — GENERATE AC");
				result.Completed = true; return result;
			}
			string hashCode = EmvCertificates.TransactionDataHashCode(r.PdolData, data1, ac1.TlvsWithoutSdad);
			var sd = EmvCertificates.VerifySdad(r.IccKey, ac1.Sdad, r.Un, hashCode);
			r.Trace.Add($"[Signed dynamic application data 9F4B] {(sd.Verified ? "VERIFIED" : "FAILED")}");
			r.Trace.AddRange(sd.Lines.Select(l => "  " + l)); r.Trace.AddRange(sd.Problems.Select(p => "  ! " + p));
			result.CdaRequested = true; result.CdaVerified1 = sd.Verified; result.Arqc = sd.Ac;
			r.Stage("Combined DDA/AC (CDA)", sd.Verified ? StageStatus.Pass : StageStatus.Fail,
				sd.Verified ? $"CDA passed: SDAD recovered with the ICC key, hash and transaction data hash code match; CID {sd.Cid}, AC {sd.Ac}" : "CDA FAILED: " + string.Join(" ", sd.Problems), "CDA — GENERATE AC");
			result.Completed = true;
			return result;
		}

		// Why offline data authentication left no ICC public key: the message the
		// ODA stage has to show, so the operator knows whether to add a CA key or
		// to look at the certificates.
		private static string NoIccKeyReason(CardReadResult r, CardImage img)
		{
			string rid = r.Aid.Length >= 10 ? r.Aid.Substring(0, 10) : r.Aid;
			if (img.First("8F") == null || img.First("90") == null) return "the card has no CA index (8F) / issuer certificate (90)";
			if (r.CaKeyUsed == null) return $"CA key RID {rid} index {img.First("8F")} is not in the CA dictionary (add it under CA keys)";
			if (img.First("9F46") == null) return "the card has no ICC certificate (9F46)";
			var oda = r.Stages.FirstOrDefault(s => s.Name == "Offline data authentication");
			return oda != null ? "certificate chain failed (" + oda.Summary + ")" : "certificate chain failed";
		}

		// fDDA (Visa qVSDC and alike): the signature in the GPO response covers
		// the terminal's UN, amount and currency and the card's 9F69. A dual
		// interface card may carry one ICC certificate per interface; when the
		// key the read recovered first does not open the signature, every other
		// ICC certificate on the card is tried and the one that works is named.
		// One readable sentence for a failed fDDA, whatever the cause.
		private static string FddaFailure(EmvCertificates.SdadCheck fd, string keyNote)
		{
			if (fd.Problems.Any(p => p.StartsWith("Not signed")))
				return $"fDDA FAILED: the 9F4B signature does not open with {keyNote}. The card signed with a key that is not the one certified in its records.";
			if (fd.Problems.Any(p => p.StartsWith("Hash")))
				return $"fDDA FAILED: the signature opens with {keyNote} but its hash does not match the terminal data (UN, amount, currency, 9F69).";
			return "fDDA FAILED: " + string.Join(" ", fd.Problems.Select(p => p.TrimEnd('.') + "."));
		}

		private static EmvCertificates.SdadCheck VerifyFdda(CardReadResult r, CardImage img, ReadOptions readOpt, AcResponse ac, out string keyNote)
		{
			string card9F69 = Ber.Find(r.GpoResponse, "9F69") ?? img.First("9F69") ?? "";
			string dyn = r.Un + readOpt.Amount + readOpt.Currency + card9F69;
			var fd = EmvCertificates.VerifyDda(r.IccKey!, ac.Sdad, dyn, fdda: true);
			keyNote = $"the ICC key from the first 9F46 ({r.IccKey!.Bytes * 8}-bit)";
			if (!fd.Verified && r.IssuerKey != null)
			{
				foreach (var occ in img.Occurrences("9F46").Skip(1))
				{
					string rem = img.Tags.FirstOrDefault(t => t.Tag == "9F48" && t.Dgi == occ.Dgi)?.Value ?? img.First("9F48") ?? "";
					string exp = img.Tags.FirstOrDefault(t => t.Tag == "9F47" && t.Dgi == occ.Dgi)?.Value ?? img.First("9F47") ?? "03";
					var cert = EmvCertificates.VerifyIccCert(r.IssuerKey, occ.Value, rem, exp, "", img.PanDigits ?? "");
					if (cert.Key == null || cert.Key.ModulusHex == r.IccKey.ModulusHex) continue;
					var alt = EmvCertificates.VerifyDda(cert.Key, ac.Sdad, dyn, fdda: true);
					if (alt.Lines.Any(l => l.Contains("header 6A")))
					{
						r.Trace.Add($"  The first ICC key does not open the fDDA signature; the ICC certificate in {(occ.Dgi.Length > 0 ? "DGI " + occ.Dgi : "another record")} does.");
						fd = alt; keyNote = $"the ICC key of the second 9F46 ({cert.Key.Bytes * 8}-bit, {(occ.Dgi.Length > 0 ? "DGI " + occ.Dgi : "another record")}: the contactless key)";
						break;
					}
				}
			}

			r.Trace.Add($"[fDDA signature 9F4B] {(fd.Verified ? "VERIFIED" : "FAILED")} over UN {r.Un} || amount {readOpt.Amount} || currency {readOpt.Currency} || 9F69 {(card9F69.Length > 0 ? card9F69 : "(absent)")} with {keyNote}");
			r.Trace.AddRange(fd.Lines.Select(l => "  " + l));
			r.Trace.AddRange(fd.Problems.Select(p => "  ! " + p));
			return fd;
		}

		// The GENERATE AC response parser lives with the reader so the GPO path can share it.
		private static AcResponse ParseAc(string resp, CardReadResult r) => EmvCardReader.ParseAc(resp, r);

		private static void DecodeIad(string iad, string scheme, CardReadResult r)
		{
			if (iad.Length == 0) return;
			var d = IadDecoder.Decode(iad, scheme);
			r.Trace.Add($"IAD {iad} — {d.Format}");
			r.Trace.AddRange(d.Lines.Select(l => "  " + l));
			r.Trace.AddRange(d.CvrBits.Select(l => "    · " + l));
		}

		// M/Chip ARPC: method 1 with the 2-byte binary response code, computed
		// under the card master key rather than the session key. Pinned by the
		// known-answer test taken from an MI Tool++ trace (MChipKnownAnswerTests).
		public static string MChipArpc(string mk, string sk, string arqc, string responseCodeHex)
			=> EmvCrypto.ArpcMethod1Hex(mk, arqc, responseCodeHex);

		public static string CidName(string cid) => cid.Length == 2 ? (cid[0] switch { '8' => "ARQC", '4' => "TC", '0' => "AAC", _ => "AAR" }) : "?";

		// Scheme default, refined by what the card announces in its IAD: a Visa
		// IAD carries the CVN, a CCD IAD (0F A5 / 0F B5) means the common
		// session key.
		public static EmvCrypto.AcMethod MethodFor(string scheme, string iad)
		{
			var m = CertificationForm.MethodForScheme(scheme);
			if (iad.Length >= 4 && iad.StartsWith("0F", StringComparison.OrdinalIgnoreCase) && (iad[2] is 'A' or 'B' or 'a' or 'b')) return EmvCrypto.AcMethod.EmvCsk;
			if (IadDecoder.IsUics(iad, scheme)) return EmvCrypto.AcMethod.UnionPay;
			if (m is EmvCrypto.AcMethod.VisaCvn18 or EmvCrypto.AcMethod.VisaCvn10 && iad.Length >= 4 && iad.StartsWith("06"))
				m = iad.Substring(2, 2) == "0A" ? EmvCrypto.AcMethod.VisaCvn10 : EmvCrypto.AcMethod.VisaCvn18;
			return m;
		}

		// The MAC input's tail after CDOL + AIP + ATC, by the convention each
		// scheme uses: Visa CVN 10 the 4-byte CVR, M/Chip the 6-byte CVR, the
		// common session key methods the whole IAD.
		private static IEnumerable<(string Name, string Hex)> Tails(string iad)
		{
			if (iad.Length >= 14) yield return ("CVR (4 bytes)", iad.Substring(6, 8));
			if (iad.Length >= 16) yield return ("CVR (6 bytes)", iad.Substring(4, 12));
			yield return ("IAD", iad);
		}

		// The terminal data the cryptogram covers. EMV (and Visa) MAC the whole
		// CDOL data as sent. M/Chip MACs only the eight EMV-minimum elements —
		// amount, other amount, country, TVR, currency, date, type, UN — and
		// ignores anything else the CDOL asked for. For the second GENERATE AC
		// the values come from CDOL2 where it lists them, else from CDOL1.
		private static readonly string[] MinimumSet = { "9F02", "9F03", "9F1A", "95", "5F2A", "9A", "9C", "9F37" };

		private sealed record DolInput(string Dol, string Data);

		private static Dictionary<string, string> DolValues(DolInput d)
		{
			var v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			int i = 0;
			foreach (var (tag, len) in EmvCardReader.DolEntries(d.Dol))
			{
				if (i + len * 2 > d.Data.Length) break;
				v[tag] = d.Data.Substring(i, len * 2);
				i += len * 2;
			}
			return v;
		}

		private static string? MinimumSetData(DolInput current, DolInput? previous)
		{
			var cur = DolValues(current);
			var prev = previous != null ? DolValues(previous) : new Dictionary<string, string>();
			var sb = new StringBuilder();
			foreach (var tag in MinimumSet)
			{
				if (cur.TryGetValue(tag, out var v) || prev.TryGetValue(tag, out v)) sb.Append(v);
				else return null;   // a mandated element is missing: not an M/Chip CDOL
			}
			return sb.ToString();
		}

		private static (EmvCrypto.AcMethod Method, string Tail)? Verify(EmvCrypto.AcMethod primary, string mk, AcResponse ac, string un, DolInput dol, DolInput? previousDol, string aip, CardReadResult r, string? fixedTail = null)
		{
			var tails = Tails(ac.Iad).ToList();
			if (fixedTail != null) tails = tails.Where(t => fixedTail.StartsWith(t.Name)).ToList();
			string preferredTail = primary switch { EmvCrypto.AcMethod.VisaCvn10 or EmvCrypto.AcMethod.UnionPay => "CVR (4 bytes)", EmvCrypto.AcMethod.MChip => "CVR (6 bytes)", _ => "IAD" };

			// Which terminal data: the whole DOL data, or the M/Chip minimum set.
			var dataSets = new List<(string Name, string Data)> { ("full DOL data", dol.Data) };
			if (MinimumSetData(dol, previousDol) is { } minimum && minimum != dol.Data) dataSets.Add(("EMV minimum set", minimum));
			if (primary is EmvCrypto.AcMethod.MChip or EmvCrypto.AcMethod.UnionPay) dataSets.Reverse();   // both MAC the EMV minimum set
			if (fixedTail != null && fixedTail.Contains("minimum set")) dataSets = dataSets.Where(d => d.Name == "EMV minimum set").ToList();

			var order = new[] { primary }.Concat(Enum.GetValues<EmvCrypto.AcMethod>().Where(x => x != primary));
			bool first = true;
			foreach (var ds in dataSets)
				foreach (var m in order)
					foreach (var t in tails.OrderBy(t => t.Name == preferredTail ? 0 : 1))
					{
						string input = ds.Data + aip + ac.Atc + t.Hex;
						string key = EmvCrypto.AcKey(m, mk, ac.Atc, un);
						bool defaultPad2 = m != EmvCrypto.AcMethod.VisaCvn10;
						// The scheme's usual padding first (ISO 9797-1 method 2 for the
						// session-key methods, method 1 for Visa CVN 10), then the other.
						foreach (bool pad2 in new[] { defaultPad2, !defaultPad2 })
						{
							string exp = EmvCrypto.Mac(key, input, pad2, 8);
							bool ok = exp.Equals(ac.Ac, StringComparison.OrdinalIgnoreCase);
							if (first) { r.Trace.Add($"MAC input ({ds.Name} || AIP || ATC || {t.Name}) = {input}"); first = false; }
							r.Trace.Add($"  {ds.Name}, {EmvCrypto.MethodName(m)}, tail {t.Name}, padding method {(pad2 ? 2 : 1)} → {exp} {(ok ? "OK" : "no")}");
							if (ok)
							{
								r.Trace.Add($"  MAC input used = {input}");
								r.Trace.Add($"  SK-AC = {key}");
								string tail = t.Name + (ds.Name == "full DOL data" ? "" : " (minimum set)") + (pad2 == defaultPad2 ? "" : $", padding method {(pad2 ? 2 : 1)}");
								return (m, tail);
							}
						}
					}
			r.Trace.Add($"  No method reproduces {ac.Ac}. MK-AC used: KCV {EmvCrypto.Kcv(mk)} (from IMK-AC, PAN and PSN); compare with the KCV of the key the card was personalised under.");
			return null;
		}
	}
}
