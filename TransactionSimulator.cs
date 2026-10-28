using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TLV_Parser
{
	// ── TRANSACTION SIMULATION ───────────────────────────────────────────
	// A card built from the prepared data (its records, AIP/AFL, keys in DGI
	// 8000) and a terminal + issuer host built from the test IMKs. The host
	// runs the same command list MI Tool++ uses against a real card:
	//   GPO → READ RECORD… → GENERATE AC (ARQC) → EXTERNAL AUTHENTICATE (ARPC)
	//   → GENERATE AC (TC / AAC) → issuer scripts (PIN CHANGE / UNBLOCK,
	//   APPLICATION BLOCK / UNBLOCK, PUT DATA, UPDATE RECORD)
	// Card risk management (CIACs, limits) is not modelled: the simulated card
	// follows the terminal's request unless blocked or told otherwise by the
	// issuer. Every APDU exchanged is kept as evidence.
	public sealed class TerminalParams
	{
		public string Amount = "000000000100", Other = "000000000000";   // 1.00
		public string Country = "0784", Currency = "0784";
		public string Tvr = "0000000000", Type = "00", Un = "12345678";
		public string Date = DateTime.Today.ToString("yyMMdd");
		public string ArcApprove = "00", ArcDecline = "05";
		public int MacBytes = 8;
	}

	// ── The card ─────────────────────────────────────────────────────────
	public sealed class SimulatedCard
	{
		private readonly CardImage _img;
		private readonly EmvCrypto.AcMethod _method;
		private readonly string _udkAc, _udkMac, _udkEnc;
		private readonly string _un;

		public int Atc;
		public string LastArqc = "";
		public bool AppBlocked, PinBlocked;
		public int PinTryCounter = 3, PinTryLimit = 3;
		public string Pin = "1234";
		public EmvCrypto.ScriptMacOrder ScriptMacOrder = EmvCrypto.ScriptMacOrder.Emv;   // the order this card's applet checks
		public bool IssuerAuthPerformed, IssuerAuthFailed;
		public string FirstAc = "", SecondAc = "";
		public readonly Dictionary<string, string> PutData = new();
		public readonly List<string> Log = new();

		public SimulatedCard(CardImage img, EmvCrypto.AcMethod method, string un)
		{
			_img = img; _method = method; _un = un;
			string k = img.First("8000") ?? throw new InvalidOperationException("DGI 8000 missing: the card has no keys");
			_udkAc = k.Substring(0, 32); _udkMac = k.Substring(32, 32); _udkEnc = k.Substring(64, 32);
		}

		public string Aid => _img.Aid ?? "";
		public string Aip => _img.Aip ?? "0000";

		// GET PROCESSING OPTIONS → format 1: 80 len AIP AFL
		public string Gpo()
		{
			// A blocked application refuses before anything changes: the ATC and
			// the last ARQC stay as they were, so an unblock script can still be
			// MACed under the previous session.
			if (AppBlocked) return "6985";
			Atc++;
			IssuerAuthPerformed = IssuerAuthFailed = false;
			FirstAc = SecondAc = "";
			string body = Aip + (_img.Afl ?? "");
			return "80" + HexUtil.BerLength(body.Length / 2) + body + "9000";
		}

		public string ReadRecord(int sfi, int rec)
		{
			if (!_img.Records.TryGetValue((sfi, rec), out var r)) return "6A83";
			return r.FullHex + "9000";
		}

		// CVR the card reports: 4 bytes in the Visa style
		//   byte 2: bits 8-7 second AC (00 AAC, 01 TC, 10 not requested), bits 6-5 first AC (00 AAC, 01 TC, 10 ARQC)
		//   byte 3: bit 7 issuer authentication performed and failed, bit 6 offline PIN failed
		private string Cvr(string firstCid, string secondCid)
		{
			int first = firstCid == "80" ? 2 : firstCid == "40" ? 1 : 0;
			int second = secondCid == "" ? 2 : secondCid == "40" ? 1 : 0;
			int b2 = (second << 6) | (first << 4);
			int b3 = (IssuerAuthFailed ? 0x40 : 0) | (PinBlocked ? 0x20 : 0);
			return "03" + b2.ToString("X2") + b3.ToString("X2") + "00";
		}

		private string Iad(string cvr) => _method == EmvCrypto.AcMethod.MChip
			? "0110" + cvr + "0000"                       // KDI, CVN, CVR(6)
			: "06" + "01" + (_method == EmvCrypto.AcMethod.VisaCvn10 ? "0A" : "12") + cvr;

		// GENERATE AC: P1 = 80 ARQC, 40 TC, 00 AAC (+10 CDA). Returns format 1:
		//   80 len CID ATC(2) AC(8) IAD
		public string GenerateAc(int p1, string cdolData)
		{
			if (AppBlocked) return "6985";
			bool second = FirstAc.Length > 0;
			string requested = (p1 & 0xC0) switch { 0x80 => "80", 0x40 => "40", _ => "00" };
			string cid = requested;
			if (second && requested == "40" && IssuerAuthFailed) cid = "00";   // no TC after a failed issuer authentication
			if (second && requested == "80") cid = "00";                       // ARQC not allowed on the second AC

			string atc = Atc.ToString("X4");
			string cvr = Cvr(second ? FirstAc : cid, second ? cid : "");
			string macInput = cdolData + Aip + atc + (_method == EmvCrypto.AcMethod.MChip ? cvr + "0000" : cvr);
			string ac = EmvCrypto.Arqc(_method, _udkAc, atc, _un, macInput);
			if (!second) { FirstAc = cid; if (cid == "80") LastArqc = ac; } else SecondAc = cid;

			string body = cid + atc + ac + Iad(cvr);
			Log.Add($"card: GENERATE AC → CID {cid} ATC {atc} AC {ac}");
			return "80" + HexUtil.BerLength(body.Length / 2) + body + "9000";
		}

		// EXTERNAL AUTHENTICATE: ARPC(8) || ARC(2). Method 1 with the session key of this ATC.
		public string ExternalAuthenticate(string data)
		{
			if (FirstAc != "80" || data.Length < 20) return "6985";
			string arpc = data.Substring(0, 16), arc = Encoding.ASCII.GetString(HexUtil.Bytes(data.Substring(16, 4)));
			string expected = EmvCrypto.ArpcMethod1(EmvCrypto.AcKey(_method, _udkAc, Atc.ToString("X4"), _un), LastArqc, arc);
			IssuerAuthPerformed = true;
			IssuerAuthFailed = !expected.Equals(arpc, StringComparison.OrdinalIgnoreCase);
			Log.Add($"card: EXTERNAL AUTHENTICATE ARC {arc} → {(IssuerAuthFailed ? "ARPC WRONG" : "ARPC OK")}");
			return "9000";
		}

		// Issuer script command with secure messaging. MAC over header || ATC || ARQC || data
		// (EMV order; Legacy on request) with SK-SMI diversified by the ARQC; data encrypted with SK-SMC (3DES ECB).
		public string Script(string cla, string ins, string p1, string p2, string dataHex, int macBytes)
		{
			if (LastArqc.Length == 0) return "6985";
			string skMac = EmvCrypto.SessionKeyForScript(_udkMac, LastArqc);
			string skEnc = EmvCrypto.SessionKeyForScript(_udkEnc, LastArqc);

			int total = dataHex.Length / 2;
			if (total < macBytes) return "6700";
			string payload = dataHex.Substring(0, (total - macBytes) * 2), mac = dataHex.Substring((total - macBytes) * 2);
			string header = cla + ins + p1 + p2 + total.ToString("X2");
			string expected = EmvCrypto.Mac(skMac, EmvCrypto.ScriptMacInput(header, Atc.ToString("X4"), LastArqc, payload, ScriptMacOrder), true, macBytes);
			if (!expected.Equals(mac, StringComparison.OrdinalIgnoreCase)) { Log.Add($"card: script {ins} MAC WRONG"); return "6982"; }

			switch (ins)
			{
				case "24":   // PIN CHANGE / UNBLOCK (P2 00 = unblock only, 01/02 = change)
					PinTryCounter = PinTryLimit; PinBlocked = false;
					if (p2 != "00")
					{
						string block = HexUtil.Hex(EmvCrypto.TripleDes(HexUtil.Bytes(skEnc), HexUtil.Bytes(payload.Substring(0, 16)), encrypt: false));
						// ISO 9564 format 2: 2 N PIN F…
						int len = Convert.ToInt32(block.Substring(1, 1), 16);
						Pin = block.Substring(2, len);
						Log.Add($"card: PIN CHANGE → new PIN {new string('*', len)} (try counter reset)");
					}
					else Log.Add("card: PIN UNBLOCK → try counter reset");
					return "9000";
				case "1E": AppBlocked = true; Log.Add("card: APPLICATION BLOCK"); return "9000";
				case "18": AppBlocked = false; Log.Add("card: APPLICATION UNBLOCK"); return "9000";
				case "DA": PutData[p1 + p2] = payload; Log.Add($"card: PUT DATA {p1}{p2} = {payload}"); return "9000";
				case "DC": Log.Add($"card: UPDATE RECORD SFI {Convert.ToInt32(p2, 16) >> 3} rec {Convert.ToInt32(p1, 16)}"); return "9000";
				default: return "6D00";
			}
		}

		// VERIFY plaintext PIN (00 20 00 80): format 2 block.
		public string Verify(string pinBlockHex)
		{
			if (PinBlocked) return "6983";
			int len = Convert.ToInt32(pinBlockHex.Substring(1, 1), 16);
			bool ok = pinBlockHex.Substring(2, len) == Pin;
			if (ok) { PinTryCounter = PinTryLimit; return "9000"; }
			PinTryCounter--;
			if (PinTryCounter <= 0) { PinBlocked = true; return "6983"; }
			return "63C" + PinTryCounter.ToString("X1");
		}
	}

	// ── The terminal and issuer host ─────────────────────────────────────
	public static class TransactionSimulator
	{
		public const string Group = "Simulated transactions";   // played against a card the tool models from the prepared data, not a real chip

		private sealed class Session
		{
			public CardImage Img; public TestKeys Keys; public TerminalParams T; public SimulatedCard Card;
			public string MkAc, MkSmi, MkSmc;   // issuer-side, from the IMKs
			public List<string> Trace = new();
			public string Arqc = "", Atc = "";
			public Session(CardImage img, TestKeys keys, TerminalParams t)
			{
				Img = img; Keys = keys; T = t;
				Card = new SimulatedCard(img, keys.Method, t.Un) { ScriptMacOrder = keys.ScriptMacOrder };
				string pan = img.PanDigits ?? "", psn = img.Psn ?? "00";
				MkAc = EmvCrypto.DeriveMasterKey(pan, psn, keys.ImkAc);
				MkSmi = EmvCrypto.DeriveMasterKey(pan, psn, keys.ImkSmi);
				MkSmc = EmvCrypto.DeriveMasterKey(pan, psn, keys.ImkSmc);
			}
			public string Send(string label, string capdu, Func<string> card)
			{
				string r = card();
				Trace.Add($"> {label,-22} {EmvCardReader.MaskPlaintextPin(capdu)}");
				Trace.Add($"< {r}");
				return r;
			}
		}

		public static List<CheckResult> Run(CardImage img, TestKeys keys, TerminalParams? terminal = null)
		{
			var t = terminal ?? new TerminalParams { Country = img.First("5F28") ?? "0784", Currency = img.First("9F42") ?? img.First("5F28") ?? "0784" };
			var list = new List<CheckResult>();
			if (img.First("8000") == null || img.PanDigits == null)
			{
				list.Add(New("T-00", "Simulated transactions").Set(CheckStatus.NotRun, "DGI 8000 or PAN missing: no card to simulate"));
				return list;
			}
			list.Add(OnlineApproval(img, keys, t));
			list.Add(OnlineDecline(img, keys, t));
			list.Add(OfflineApproval(img, keys, t));
			list.Add(UnableToGoOnline(img, keys, t));
			list.Add(WrongArpc(img, keys, t));
			list.Add(PinChangeScript(img, keys, t, 4));
			list.Add(PinUnblockScript(img, keys, t, 8));
			list.Add(AppBlockUnblock(img, keys, t));
			list.Add(PutDataAndUpdateRecord(img, keys, t));
			list.Add(TamperedScriptRejected(img, keys, t));
			return list;
		}

		private static CheckResult New(string id, string name) => new() { Id = id, Name = name, Group = Group, Reference = "EMV Book 3 §10, Book 2 §8-9" };

		// ── Building blocks ──────────────────────────────────────────────
		private static string Tlv(string tag, string v) => tag + HexUtil.BerLength(v.Length / 2) + v;

		private static string PdolData(Session s)
		{
			string? pdol = s.Img.First("9F38");
			if (pdol == null || !CertificationEngine.DolWellFormed(pdol, out _, out var entries)) return "";
			return string.Concat(entries.Select(e => TerminalValue(s, e.Tag, e.Len)));
		}

		private static string CdolData(Session s, string tag)
		{
			string? dol = s.Img.First(tag);
			if (dol == null || !CertificationEngine.DolWellFormed(dol, out _, out var entries)) return "";
			return string.Concat(entries.Select(e => TerminalValue(s, e.Tag, e.Len)));
		}

		private static string TerminalValue(Session s, string tag, int len)
		{
			string v = tag switch
			{
				"9F02" => s.T.Amount, "9F03" => s.T.Other, "9F1A" => s.T.Country, "95" => s.T.Tvr,
				"5F2A" => s.T.Currency, "9A" => s.T.Date, "9C" => s.T.Type, "9F37" => s.T.Un,
				"9F35" => "22", "9F33" => "E0F8C8", "9F40" => "F000F0A001", "9F66" => "36000000",
				"9F34" => "410302", "9F21" => "120000", "9F45" => "0000", "9F4C" => "0000000000000000",
				"8A" => "3030", "9F53" => "52", "9F6E" => "00000000",
				_ => ""
			};
			return v.PadRight(len * 2, '0').Substring(0, len * 2);
		}

		// The MAC input the issuer host rebuilds from the CDOL data and the card response.
		private static string HostAcInput(Session s, string cdol1, string aip, string atc, string iad)
		{
			// M/Chip IAD: KDI CVN CVR(6); Visa IAD: 06 DKI CVN CVR(4). The card MACs the same bytes.
			string cvr = s.Keys.Method == EmvCrypto.AcMethod.MChip ? iad.Substring(4, 12) : iad.Substring(6, 8);
			return cdol1 + aip + atc + cvr;
		}

		private static bool StartTransaction(Session s, CheckResult r)
		{
			string pdol = PdolData(s);
			string gpo = s.Send("GPO", "80A80000" + ((pdol.Length / 2) + 2).ToString("X2") + Tlv("83", pdol) + "00", () => s.Card.Gpo());
			if (!gpo.EndsWith("9000")) { r.Set(CheckStatus.Fail, $"GPO refused: {gpo}"); return false; }

			string? afl = s.Img.Afl;
			if (afl != null)
				for (int i = 0; i < afl.Length; i += 8)
				{
					int sfi = Convert.ToInt32(afl.Substring(i, 2), 16) >> 3, first = Convert.ToInt32(afl.Substring(i + 2, 2), 16), last = Convert.ToInt32(afl.Substring(i + 4, 2), 16);
					for (int n = first; n <= last; n++)
					{
						string resp = s.Send($"READ RECORD {sfi}/{n}", $"00B2{n:X2}{(sfi << 3) | 4:X2}00", () => s.Card.ReadRecord(sfi, n));
						if (!resp.EndsWith("9000")) { r.Set(CheckStatus.Fail, $"READ RECORD SFI {sfi} record {n} failed: {resp}"); return false; }
					}
				}
			return true;
		}

		// First GENERATE AC + host verification. Returns the CID or null on failure.
		private static string? FirstGenerateAc(Session s, CheckResult r, int p1, bool expectVerify = true)
		{
			string cdol1 = CdolData(s, "8C");
			string resp = s.Send($"GENERATE AC ({(p1 == 0x80 ? "ARQC" : p1 == 0x40 ? "TC" : "AAC")})", $"80AE{p1:X2}00{cdol1.Length / 2:X2}{cdol1}00", () => s.Card.GenerateAc(p1, cdol1));
			if (!resp.EndsWith("9000")) { r.Set(CheckStatus.Fail, $"GENERATE AC refused: {resp}"); return null; }

			string body = resp.Substring(4, resp.Length - 8);
			string cid = body.Substring(0, 2), atc = body.Substring(2, 4), ac = body.Substring(6, 16), iad = body.Substring(22);
			s.Arqc = ac; s.Atc = atc;
			r.Evidence.Add($"  card: CID {cid} ATC {atc} AC {ac} IAD {iad}");

			if (!expectVerify) return cid;
			string input = HostAcInput(s, cdol1, s.Card.Aip, atc, iad);
			string hostAc = EmvCrypto.Arqc(s.Keys.Method, s.MkAc, atc, s.T.Un, input);
			bool ok = hostAc.Equals(ac, StringComparison.OrdinalIgnoreCase);
			r.Evidence.Add($"  host: MK from IMK-AC, SK for ATC {atc} → AC {hostAc} {(ok ? "OK" : "MISMATCH")}");
			if (!ok) { r.Set(CheckStatus.Fail, "Host could not verify the card's cryptogram: the card's UDK-AC does not derive from the IMK-AC"); return null; }
			return cid;
		}

		private static string SecondGenerateAc(Session s, int p1)
		{
			string cdol2 = CdolData(s, "8D");
			string resp = s.Send($"GENERATE AC 2 ({(p1 == 0x40 ? "TC" : "AAC")})", $"80AE{p1:X2}00{cdol2.Length / 2:X2}{cdol2}00", () => s.Card.GenerateAc(p1, cdol2));
			return resp.EndsWith("9000") ? resp.Substring(4, 2) : resp;
		}

		private static string ExternalAuthenticate(Session s, string arc, string? arpcOverride = null)
		{
			string sk = EmvCrypto.AcKey(s.Keys.Method, s.MkAc, s.Atc, s.T.Un);
			string arpc = arpcOverride ?? EmvCrypto.ArpcMethod1(sk, s.Arqc, arc);
			string data = arpc + HexUtil.Hex(Encoding.ASCII.GetBytes(arc));
			return s.Send($"EXTERNAL AUTH (ARC {arc})", "0082000010" + data, () => s.Card.ExternalAuthenticate(data));
		}

		private static string ScriptCommand(Session s, string ins, string p1, string p2, string payload, int macBytes, bool tamper = false)
		{
			string skMac = EmvCrypto.SessionKeyForScript(s.MkSmi, s.Arqc);
			int total = payload.Length / 2 + macBytes;
			string header = "84" + ins + p1 + p2 + total.ToString("X2");
			string mac = EmvCrypto.Mac(skMac, EmvCrypto.ScriptMacInput(header, s.Atc, s.Arqc, payload, s.Keys.ScriptMacOrder), true, macBytes);
			if (tamper) mac = HexUtil.Hex(EmvCrypto.Xor(HexUtil.Bytes(mac), HexUtil.Bytes("01".PadRight(mac.Length, '0'))));
			string data = payload + mac;
			return s.Send($"SCRIPT 84 {ins}", header + data, () => s.Card.Script("84", ins, p1, p2, data, macBytes));
		}

		private static string EncryptedPinBlock(Session s, string pin)
		{
			string block = "2" + pin.Length.ToString("X1") + pin.PadRight(14, 'F');
			return HexUtil.Hex(EmvCrypto.TripleDes(HexUtil.Bytes(EmvCrypto.SessionKeyForScript(s.MkSmc, s.Arqc)), HexUtil.Bytes(block)));
		}

		private static CheckResult Finish(Session s, CheckResult r, bool pass, string summary)
		{
			r.Evidence.AddRange(s.Trace.Select(l => "  " + l));
			r.Evidence.AddRange(s.Card.Log.Select(l => "  " + l));
			return r.Set(pass ? CheckStatus.Pass : CheckStatus.Fail, summary);
		}

		// ── Scenarios ────────────────────────────────────────────────────
		private static CheckResult OnlineApproval(CardImage img, TestKeys k, TerminalParams t)
		{
			var r = New("T-01", "Online approval: ARQC verified, ARPC accepted, TC returned");
			var s = new Session(img, k, t);
			r.Evidence.Add($"Method {EmvCrypto.MethodName(k.Method)}; amount {t.Amount}, country {t.Country}, currency {t.Currency}, UN {t.Un}");
			if (!StartTransaction(s, r)) return Finish(s, r, false, r.Summary);
			string? cid = FirstGenerateAc(s, r, 0x80);
			if (cid == null) return Finish(s, r, false, r.Summary);
			if (cid != "80") return Finish(s, r, false, $"Card returned CID {cid} instead of an ARQC");
			ExternalAuthenticate(s, t.ArcApprove);
			string second = SecondGenerateAc(s, 0x40);
			bool ok = second == "40" && s.Card.IssuerAuthPerformed && !s.Card.IssuerAuthFailed;
			return Finish(s, r, ok, ok ? "ARQC verified by the host, ARPC accepted by the card, TC returned" : $"Second GENERATE AC returned {second}");
		}

		private static CheckResult OnlineDecline(CardImage img, TestKeys k, TerminalParams t)
		{
			var r = New("T-02", "Online decline: issuer ARC 05 → AAC");
			var s = new Session(img, k, t);
			if (!StartTransaction(s, r) || FirstGenerateAc(s, r, 0x80) == null) return Finish(s, r, false, r.Summary);
			ExternalAuthenticate(s, t.ArcDecline);
			string second = SecondGenerateAc(s, 0x00);
			bool ok = second == "00" && !s.Card.IssuerAuthFailed;
			return Finish(s, r, ok, ok ? "Issuer decline honoured with an AAC after a valid ARPC" : $"Second GENERATE AC returned {second}");
		}

		private static CheckResult OfflineApproval(CardImage img, TestKeys k, TerminalParams t)
		{
			var r = New("T-03", "Offline approval: TC on the first GENERATE AC, verified by the host");
			var s = new Session(img, k, t);
			if (!StartTransaction(s, r)) return Finish(s, r, false, r.Summary);
			string? cid = FirstGenerateAc(s, r, 0x40);
			if (cid == null) return Finish(s, r, false, r.Summary);
			bool ok = cid == "40";
			return Finish(s, r, ok, ok ? "TC returned offline and its cryptogram verifies at the host (clearing)" : $"Card returned CID {cid}");
		}

		private static CheckResult UnableToGoOnline(CardImage img, TestKeys k, TerminalParams t)
		{
			var r = New("T-04", "Unable to go online: second GENERATE AC without issuer authentication");
			var s = new Session(img, k, t);
			if (!StartTransaction(s, r) || FirstGenerateAc(s, r, 0x80) == null) return Finish(s, r, false, r.Summary);
			string second = SecondGenerateAc(s, 0x00);   // terminal default action: decline
			bool ok = second == "00" && !s.Card.IssuerAuthPerformed;
			return Finish(s, r, ok, ok ? "Card completed with an AAC; CVR shows no issuer authentication" : $"Second GENERATE AC returned {second}");
		}

		private static CheckResult WrongArpc(CardImage img, TestKeys k, TerminalParams t)
		{
			var r = New("T-05", "Wrong ARPC: issuer authentication fails, card refuses a TC");
			var s = new Session(img, k, t);
			if (!StartTransaction(s, r) || FirstGenerateAc(s, r, 0x80) == null) return Finish(s, r, false, r.Summary);
			ExternalAuthenticate(s, t.ArcApprove, arpcOverride: "0000000000000000");
			string second = SecondGenerateAc(s, 0x40);
			bool ok = s.Card.IssuerAuthFailed && second == "00";
			return Finish(s, r, ok, ok ? "Card detected the bad ARPC and returned an AAC instead of a TC" : $"Second GENERATE AC returned {second}, issuer auth failed = {s.Card.IssuerAuthFailed}");
		}

		private static CheckResult PinChangeScript(CardImage img, TestKeys k, TerminalParams t, int macBytes)
		{
			var r = New("T-06", $"Issuer script: PIN CHANGE, {macBytes}-byte MAC, new PIN accepted by VERIFY");
			var s = new Session(img, k, t);
			if (!StartTransaction(s, r) || FirstGenerateAc(s, r, 0x80) == null) return Finish(s, r, false, r.Summary);
			ExternalAuthenticate(s, t.ArcApprove);
			SecondGenerateAc(s, 0x40);
			string resp = ScriptCommand(s, "24", "00", "02", EncryptedPinBlock(s, "9876"), macBytes);
			if (resp != "9000") return Finish(s, r, false, $"PIN CHANGE rejected: {resp}");
			string verify = s.Send("VERIFY (new PIN)", "002000800824" + "9876FFFFFFFF", () => s.Card.Verify("249876FFFFFFFFFF"));
			bool ok = verify == "9000";
			return Finish(s, r, ok, ok ? "Script MAC accepted, PIN block decrypted with SK-SMC, new PIN verifies" : $"VERIFY with the new PIN returned {verify}");
		}

		private static CheckResult PinUnblockScript(CardImage img, TestKeys k, TerminalParams t, int macBytes)
		{
			var r = New("T-07", $"Issuer script: PIN UNBLOCK after three wrong PINs, {macBytes}-byte MAC");
			var s = new Session(img, k, t);
			if (!StartTransaction(s, r)) return Finish(s, r, false, r.Summary);
			for (int i = 0; i < 3; i++) s.Send("VERIFY (wrong PIN)", "002000800820" + "0000FFFFFFFF", () => s.Card.Verify("240000FFFFFFFFFF"));
			if (!s.Card.PinBlocked) return Finish(s, r, false, "PIN was not blocked after three wrong attempts");
			r.Evidence.Add("  card: PIN blocked after 3 wrong attempts");
			if (FirstGenerateAc(s, r, 0x80) == null) return Finish(s, r, false, r.Summary);
			ExternalAuthenticate(s, t.ArcApprove);
			SecondGenerateAc(s, 0x40);
			string resp = ScriptCommand(s, "24", "00", "00", "", macBytes);
			if (resp != "9000") return Finish(s, r, false, $"PIN UNBLOCK rejected: {resp}");
			string verify = s.Send("VERIFY (PIN)", "002000800824" + "1234FFFFFFFF", () => s.Card.Verify("241234FFFFFFFFFF"));
			bool ok = verify == "9000" && !s.Card.PinBlocked;
			return Finish(s, r, ok, ok ? "PIN unblocked by script; original PIN verifies again" : $"After unblock VERIFY returned {verify}");
		}

		private static CheckResult AppBlockUnblock(CardImage img, TestKeys k, TerminalParams t)
		{
			var r = New("T-08", "Issuer scripts: APPLICATION BLOCK stops the next transaction, UNBLOCK restores it");
			var s = new Session(img, k, t);
			if (!StartTransaction(s, r) || FirstGenerateAc(s, r, 0x80) == null) return Finish(s, r, false, r.Summary);
			ExternalAuthenticate(s, t.ArcApprove);
			SecondGenerateAc(s, 0x40);
			if (ScriptCommand(s, "1E", "00", "00", "", t.MacBytes) != "9000") return Finish(s, r, false, "APPLICATION BLOCK rejected");
			string gpo = s.Send("GPO (blocked)", "80A8000002830000", () => s.Card.Gpo());
			if (gpo != "6985") return Finish(s, r, false, $"Blocked application still answered GPO with {gpo}");
			// The unblock script is sent under the last valid ARQC session.
			if (ScriptCommand(s, "18", "00", "00", "", t.MacBytes) != "9000") return Finish(s, r, false, "APPLICATION UNBLOCK rejected");
			string gpo2 = s.Send("GPO (unblocked)", "80A8000002830000", () => s.Card.Gpo());
			bool ok = gpo2.EndsWith("9000");
			return Finish(s, r, ok, ok ? "Blocked: GPO 6985. Unblocked: GPO 9000." : $"After unblock GPO returned {gpo2}");
		}

		private static CheckResult PutDataAndUpdateRecord(CardImage img, TestKeys k, TerminalParams t)
		{
			var r = New("T-09", "Issuer scripts: PUT DATA and UPDATE RECORD with valid MACs");
			var s = new Session(img, k, t);
			if (!StartTransaction(s, r) || FirstGenerateAc(s, r, 0x80) == null) return Finish(s, r, false, r.Summary);
			ExternalAuthenticate(s, t.ArcApprove);
			SecondGenerateAc(s, 0x40);
			string put = ScriptCommand(s, "DA", "9F", "14", "05", t.MacBytes);            // 9F14 lower consecutive offline limit = 5
			string upd = ScriptCommand(s, "DC", "01", "0C", Tlv("70", Tlv("5F30", "0201")), t.MacBytes);   // SFI 1 record 1
			bool ok = put == "9000" && upd == "9000" && s.Card.PutData.TryGetValue("9F14", out var v) && v == "05";
			return Finish(s, r, ok, ok ? "Both scripts accepted; 9F14 now 05 on the card" : $"PUT DATA {put}, UPDATE RECORD {upd}");
		}

		private static CheckResult TamperedScriptRejected(CardImage img, TestKeys k, TerminalParams t)
		{
			var r = New("T-10", "Tampered script MAC is rejected by the card (6982)");
			var s = new Session(img, k, t);
			if (!StartTransaction(s, r) || FirstGenerateAc(s, r, 0x80) == null) return Finish(s, r, false, r.Summary);
			ExternalAuthenticate(s, t.ArcApprove);
			SecondGenerateAc(s, 0x40);
			string resp = ScriptCommand(s, "1E", "00", "00", "", t.MacBytes, tamper: true);
			bool ok = resp == "6982" && !s.Card.AppBlocked;
			return Finish(s, r, ok, ok ? "Card refused the tampered MAC and stayed unblocked" : $"Card answered {resp}, blocked = {s.Card.AppBlocked}");
		}
	}
}
