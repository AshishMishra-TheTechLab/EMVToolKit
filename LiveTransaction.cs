using System.Text;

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
		public string Csu = "08800000";          // "issuer approves" for ARPC method 2 (as MI Tool sends it)
		public int MacBytes = 8;
		public bool Cda = true;                  // request CDA when the AIP allows it and the ICC key was recovered
		public string OfflinePin = "";           // typed for offline PIN CVM rules; empty = "PIN not entered"
		public FirstAcChoice FirstAc = FirstAcChoice.TerminalDecision;
		public ScriptTiming ScriptTiming = ScriptTiming.AfterFinalAc;
	}

	public enum FirstAcChoice { TerminalDecision, Arqc, Tc, Aac, ArqcUnableToGoOnline }
	public enum ScriptTiming { AfterFinalAc, BeforeFinalAc }

	public sealed class LiveTransactionResult
	{
		public CardReadResult Read = new();
		public readonly List<string> Summary = new();
		public string Method = "";               // cryptogram method + MAC input that verified
		public string Cid1 = "", Cid2 = "", Atc = "", Arqc = "", Iad1 = "", Tc = "", Iad2 = "";
		public bool CdaRequested, CdaVerified1, CdaVerified2;
		public bool ArqcVerified, IssuerAuthSent, TcVerified, ScriptSent, ScriptAccepted;
		public bool Completed;                   // the flow ran to its natural end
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
			var result = new LiveTransactionResult();
			var r = EmvCardReader.Read(card, readOpt, catalog);
			result.Read = r;
			var img = r.Image ?? throw new CardReadException("The card data could not be built into an image; no transaction.", r);
			string pan = img.PanDigits ?? throw new CardReadException("No PAN (5A) in the records; the issuer keys cannot be derived.", r);
			string psn = img.Psn ?? "00";
			string? cdol1 = img.First("8C");
			if (cdol1 == null) throw new CardReadException("No CDOL1 (8C) in the records; GENERATE AC cannot be built.", r);
			string cdol2 = img.First("8D") ?? "";
			if (keys.ImkAc.Length is not (32 or 48)) throw new CardReadException("IMK-AC must be 32 or 48 hex characters.", r);
			string aip = img.Aip ?? r.Aip;

			// ── Offline data authentication choice ───────────────────────
			bool aipCda = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x01) != 0;
			bool aipDda = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x20) != 0;
			bool cda = keys.Cda && aipCda && r.IccKey != null;
			result.CdaRequested = cda;
			if (!cda && aipDda) EmvCardReader.DynamicDataAuthentication(card, r, readOpt);

			// ── Cardholder verification, then the terminal's decision ────
			var cvm = EmvCardReader.CardholderVerification(card, r, readOpt, keys.OfflinePin);
			r.Stage("Cardholder verification", cvm.Status, cvm.Summary + $" (CVM results 9F34 {cvm.Results})", "CARDHOLDER VERIFICATION");
			string decision = EmvCardReader.TerminalActionAnalysis(r, readOpt, addStage: false);
			r.TerminalDecision = decision;
			string requested = keys.FirstAc switch { FirstAcChoice.Arqc or FirstAcChoice.ArqcUnableToGoOnline => "ARQC", FirstAcChoice.Tc => "TC", FirstAcChoice.Aac => "AAC", _ => decision };
			var terminalData = new Dictionary<string, string> { ["95"] = r.Tvr, ["9F34"] = cvm.Results };
			foreach (var (k, v) in readOpt.Terminal) if (k is "95" or "9F34") terminalData[k] = v;   // typed terminal data still wins

			// ── First GENERATE AC ────────────────────────────────────────
			r.Section(cda ? "FIRST GENERATE AC — CDA" : "FIRST GENERATE AC");
			r.Trace.Add($"Terminal action analysis: TVR {r.Tvr} → {decision}" + (requested != decision ? $"; overridden to {requested}" : ""));
			if (keys.Cda && aipCda && r.IccKey == null) r.Trace.Add("AIP offers CDA but the ICC key was not recovered (no CA key): requested without CDA.");
			string data1 = EmvCardReader.FillDol(cdol1, readOpt, r.Un, r, terminalData);
			int reqBits = requested switch { "TC" => 0x40, "AAC" => 0x00, _ => 0x80 };
			int p1 = reqBits | (cda && requested != "AAC" ? 0x10 : 0);
			var (resp1, sw1) = EmvCardReader.Send(card, r, $"GENERATE AC ({requested}{(cda && requested != "AAC" ? " + CDA" : "")})", $"80AE{p1:X2}00" + (data1.Length / 2).ToString("X2") + data1 + "00");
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
			string? atcBefore = r.Data.TryGetValue("9F36", out var atcB) ? atcB : null;
			bool atcOk = atcBefore == null || (Convert.ToInt32(ac1.Atc, 16) == Convert.ToInt32(atcBefore, 16) + 1);
			r.Trace.Add(atcBefore == null ? $"ATC {ac1.Atc} (no GET DATA value to compare with)" : $"ATC {atcBefore} before → {ac1.Atc} in the response: {(atcOk ? "incremented by one" : "NOT incremented by one")}");
			r.Stage("First GENERATE AC" + (cda ? " with CDA" : ""),
				ac1.Sdad.Length > 0 && !result.CdaVerified1 ? StageStatus.Fail : !atcOk ? StageStatus.Fail : got == "AAC" ? StageStatus.Warn : StageStatus.Pass,
				$"Requested {requested}, card returned {got} (CID {ac1.Cid}), ATC {ac1.Atc}, AC {ac1.Ac}" +
				(ac1.Sdad.Length > 0 ? (result.CdaVerified1 ? "; CDA passed" : "; CDA FAILED") : "") +
				(!atcOk ? "; ATC did not increment by one" : "") +
				(got != requested ? "; " + cardAction : ""), stage1);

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
			bool method2 = keys.Arpc switch { ArpcChoice.Method1 => false, ArpcChoice.Method2 => true, _ => m is EmvCrypto.AcMethod.VisaCvn18 or EmvCrypto.AcMethod.EmvCsk };
			// Method 1 response code: EMV and Visa use the 2-character ASCII ARC
			// ("00" → 3030); M/Chip uses a 2-byte binary ARPC response code
			// (0010 = approved), and the card sees the same bytes it was MACed with.
			bool mchip = m == EmvCrypto.AcMethod.MChip;
			string rcHex = mchip ? keys.MChipResponseCode : HexUtil.Hex(Encoding.ASCII.GetBytes(keys.Arc));
			string authData = method2
				? EmvCrypto.ArpcMethod2(sk, ac1.Ac, keys.Csu) + keys.Csu
				: mchip ? MChipArpc(mkAc, sk, ac1.Ac, rcHex) + rcHex
				: EmvCrypto.ArpcMethod1Hex(sk, ac1.Ac, rcHex) + rcHex;
			r.Trace.Add(method2
				? $"ARPC method 2: MAC(SK-AC)[ARQC {ac1.Ac} || CSU {keys.Csu}] (4 bytes) || CSU = {authData}"
				: mchip ? $"ARPC (M/Chip): 3DES(MK-AC {mkAc})[ARQC xor ARPC response code {rcHex}] || {rcHex} = {authData}"
				: $"ARPC method 1: 3DES(SK-AC {sk})[ARQC xor ARC {rcHex}] || {rcHex} = {authData}");
			result.Summary.Add($"ARPC method {(method2 ? "2 (CSU " + keys.Csu + ")" : "1 (" + (mchip ? "ARPC response code " + rcHex : "ARC " + keys.Arc) + ")")}: issuer authentication data {authData}");

			bool aipExtAuth = aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & 0x04) != 0;
			var overrides = new Dictionary<string, string>(terminalData) { ["8A"] = HexUtil.Hex(Encoding.ASCII.GetBytes(keys.Arc)) };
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

			// ── Script before the final GENERATE AC (tag 71) ─────────────
			if (keys.Script != ScriptChoice.None && keys.ScriptTiming == ScriptTiming.BeforeFinalAc)
				SendScript(card, r, result, keys, pan, psn, ac1, "before final GENERATE AC");
			overrides["95"] = readOpt.Terminal.TryGetValue("95", out var tvrTyped) ? tvrTyped : r.Tvr;   // TVR may have gained script bits

			// ── Second GENERATE AC ───────────────────────────────────────
			r.Section(cda ? "SECOND GENERATE AC — CDA" : "SECOND GENERATE AC");
			string data2 = EmvCardReader.FillDol(cdol2, readOpt, r.Un, r, overrides);
			int p2 = 0x40 | (cda ? 0x10 : 0);
			var (resp2, sw2) = EmvCardReader.Send(card, r, $"GENERATE AC (TC{(cda ? " + CDA" : "")})", $"80AE{p2:X2}00" + (data2.Length / 2).ToString("X2") + data2 + "00");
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
			string mac = EmvCrypto.Mac(skMac, ac1.Atc + ac1.Ac + header, true, keys.MacBytes);
			r.Trace.Add($"MAC input ATC {ac1.Atc} || ARQC {ac1.Ac} || header {header} → {mac}");
			var (_, swS) = EmvCardReader.Send(card, r, $"SCRIPT {name} (tag {(when == "before final GENERATE AC" ? "71" : "72")})", header + mac);
			result.ScriptSent = true;
			result.ScriptAccepted = swS == "9000";
			if (!result.ScriptAccepted) EmvCardReader.SetTvr(r, 5, when.StartsWith("before") ? EmvCardReader.Tvr5ScriptBefore : EmvCardReader.Tvr5ScriptAfter);
			result.Summary.Add(swS == "9000"
				? $"Script {name} ({when}) accepted: the MAC under the IMK-SMI session key is right."
				: $"Script {name} ({when}) returned {swS} ({EmvCardReader.SwText(swS)}): the card rejected the MAC or the command.");
			r.Stage($"Issuer script ({when})", result.ScriptAccepted ? StageStatus.Pass : StageStatus.Fail,
				$"{name} {(result.ScriptAccepted ? "accepted (9000)" : $"refused with {swS} ({EmvCardReader.SwText(swS)})")}", $"ISSUER SCRIPT ({when})");
		}

		// ── Pieces ───────────────────────────────────────────────────────
		private sealed record AcResponse(string Cid, string Atc, string Ac, string Iad, string Sdad, string TlvsWithoutSdad);

		private static AcResponse ParseAc(string resp, CardReadResult r)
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
			string preferredTail = primary switch { EmvCrypto.AcMethod.VisaCvn10 => "CVR (4 bytes)", EmvCrypto.AcMethod.MChip => "CVR (6 bytes)", _ => "IAD" };

			// Which terminal data: the whole DOL data, or the M/Chip minimum set.
			var dataSets = new List<(string Name, string Data)> { ("full DOL data", dol.Data) };
			if (MinimumSetData(dol, previousDol) is { } minimum && minimum != dol.Data) dataSets.Add(("M/Chip minimum set", minimum));
			if (primary == EmvCrypto.AcMethod.MChip) dataSets.Reverse();
			if (fixedTail != null && fixedTail.Contains("minimum set")) dataSets = dataSets.Where(d => d.Name == "M/Chip minimum set").ToList();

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
								string tail = t.Name + (ds.Name == "full DOL data" ? "" : " (M/Chip minimum set)") + (pad2 == defaultPad2 ? "" : $", padding method {(pad2 ? 2 : 1)}");
								return (m, tail);
							}
						}
					}
			r.Trace.Add($"  No method reproduces {ac.Ac}. MK-AC used: KCV {EmvCrypto.Kcv(mk)} (from IMK-AC, PAN and PSN); compare with the KCV of the key the card was personalised under.");
			return null;
		}
	}
}
