using System.Text;

namespace TLV_Parser
{
	// Issuer Application Data (9F10) and the Card Verification Results inside
	// it, by the layout the scheme uses:
	//   Visa   : 06 | DKI | CVN | CVR (4)  [| IDD]
	//   M/Chip : KDI | CVN | CVR (6) | DAC/IDN …
	//   CCD    : 0F | CCI (format nibble, CVN nibble) | DKI | CVR (5, or 8 in
	//            the RuPay/qSPARC "B" format used by Jaywan) | counters | IDD
	public static class IadDecoder
	{
		public sealed class Result
		{
			public string Format = "";
			public string Cvn = "", Dki = "", Cvr = "";
			public readonly List<string> Lines = new();
			public readonly List<string> CvrBits = new();
		}

		public static Result Decode(string iad, string scheme)
		{
			var r = new Result();
			iad = (iad ?? "").ToUpperInvariant();
			if (iad.Length < 8) { r.Format = "unknown"; r.Lines.Add($"IAD {iad} too short to decode"); return r; }

			if (iad.StartsWith("0F") && iad.Length >= 8 && (iad[2] == 'A' || iad[2] == 'B'))
			{
				bool b = iad[2] == 'B';
				int cvrLen = b ? 8 : 5;
				r.Format = b ? "CCD format B (RuPay / qSPARC)" : "CCD format A";
				r.Cvn = iad.Substring(3, 1); r.Dki = iad.Substring(4, 2);
				r.Cvr = iad.Length >= 6 + cvrLen * 2 ? iad.Substring(6, cvrLen * 2) : "";
				r.Lines.Add($"Length {iad.Substring(0, 2)}, CCI {iad.Substring(2, 2)}: format {iad[2]}, cryptogram version {r.Cvn} ({(r.Cvn == "5" ? "CCD 4.1, EMV common session key" : r.Cvn == "6" ? "CCD 4.2" : "proprietary")})");
				r.Lines.Add($"Derivation key index {r.Dki}");
				r.Lines.Add($"CVR ({cvrLen} bytes) {r.Cvr}");
				if (b && iad.Length >= 22 + 28)
				{
					string counters = iad.Substring(22, 28);
					r.Lines.Add($"Counters {counters}: global balance {counters.Substring(0, 12)}, service balance {counters.Substring(12, 12)}, RFU {counters.Substring(24)}");
					if (iad.Length >= 50 + 14)
					{
						string idd = iad.Substring(50, 14);
						r.Lines.Add($"Issuer discretionary data {idd}: service ID {idd.Substring(0, 4)}, service management {idd.Substring(4, 4)}, service compat {idd.Substring(8, 2)}, host compat {idd.Substring(10, 2)}");
					}
				}
				else if (!b && iad.Length > 16) r.Lines.Add($"Issuer discretionary data {iad.Substring(16)}");
				r.CvrBits.AddRange(b ? CvrRuPay(r.Cvr) : CvrCcd(r.Cvr));
				return r;
			}

			if (IsUics(iad, scheme))
			{
				r.Format = "UnionPay (UICS)";
				r.Dki = iad.Substring(2, 2); r.Cvn = iad.Substring(4, 2); r.Cvr = iad.Substring(6, 8);
				string alg = iad.Length >= 16 ? iad.Substring(14, 2) : "";
				r.Lines.Add($"Length {iad.Substring(0, 2)}, DKI {r.Dki}, CVN {r.Cvn}, CVR {r.Cvr}" + (alg.Length > 0 ? $", algorithm {alg} ({(alg == "01" ? "PBOC-EMV, 3DES" : alg == "04" ? "SM4" : "proprietary")})" : ""));
				if (iad.Length > 16) r.Lines.Add($"Issuer discretionary data {iad.Substring(16)}");
				r.CvrBits.AddRange(CvrUics(r.Cvr));
				return r;
			}

			if (iad.StartsWith("06") && scheme is "Visa" or "UnionPay" or "Maal" or "Jaywan" && iad.Length >= 14)
			{
				r.Format = "Visa (VIS)";
				r.Dki = iad.Substring(2, 2); r.Cvn = iad.Substring(4, 2); r.Cvr = iad.Substring(6, 8);
				r.Lines.Add($"Length 06, DKI {r.Dki}, CVN {r.Cvn} ({(r.Cvn == "0A" ? "10" : r.Cvn == "12" ? "18" : r.Cvn == "16" ? "22" : Convert.ToInt32(r.Cvn, 16).ToString())}), CVR {r.Cvr}");
				if (iad.Length > 14) r.Lines.Add($"Issuer discretionary data {iad.Substring(14)}");
				r.CvrBits.AddRange(CvrVisa(r.Cvr));
				return r;
			}

			r.Format = "M/Chip";
			r.Dki = iad.Substring(0, 2); r.Cvn = iad.Substring(2, 2); r.Cvr = iad.Length >= 16 ? iad.Substring(4, 12) : "";
			r.Lines.Add($"KDI {r.Dki}, CVN {r.Cvn}, CVR {r.Cvr}");
			if (iad.Length > 16) r.Lines.Add($"DAC/IDN and counters {iad.Substring(16)}");
			r.CvrBits.AddRange(CvrMChip(r.Cvr));
			return r;
		}

		// UnionPay UICS IAD: 07 | DKI | CVN | CVR (4, first byte the length 03) | algorithm indicator.
		public static bool IsUics(string iad, string scheme) =>
			scheme == "UnionPay" && iad.Length >= 14 && iad.StartsWith("07") && iad.Substring(6, 2) == "03";

		private static IEnumerable<string> CvrUics(string cvr)
		{
			if (cvr.Length < 8) yield break;
			int b2 = Convert.ToInt32(cvr.Substring(2, 2), 16), b3 = Convert.ToInt32(cvr.Substring(4, 2), 16), b4 = Convert.ToInt32(cvr.Substring(6, 2), 16);
			string second = (b2 >> 6) switch { 0 => "AAC", 1 => "TC", 2 => "not requested", _ => "RFU" };
			string first = ((b2 >> 4) & 3) switch { 0 => "AAC", 1 => "TC", 2 => "ARQC", _ => "RFU" };
			yield return $"AC returned in 2nd GENERATE AC: {second}; in 1st GENERATE AC: {first}";
			if ((b2 & 0x08) != 0) yield return "Issuer authentication performed and failed";
			if ((b2 & 0x04) != 0) yield return "Offline PIN verification performed";
			if ((b2 & 0x02) != 0) yield return "Offline PIN verification failed";
			if ((b2 & 0x01) != 0) yield return "Unable to go online";
			if ((b3 & 0x80) != 0) yield return "Last online transaction not completed";
			if ((b3 & 0x40) != 0) yield return "PIN try limit exceeded";
			if ((b3 & 0x20) != 0) yield return "Exceeded velocity checking counters";
			if ((b3 & 0x10) != 0) yield return "New card";
			if ((b3 & 0x08) != 0) yield return "Issuer authentication failure on last online transaction";
			if ((b3 & 0x04) != 0) yield return "Issuer authentication not performed after online authorisation";
			if ((b3 & 0x02) != 0) yield return "Application blocked by card because PIN try limit exceeded";
			if ((b3 & 0x01) != 0) yield return "Offline static data authentication failed on last transaction";
			yield return $"Issuer script commands: {b4 >> 4}";
			if ((b4 & 0x08) != 0) yield return "Issuer script processing failed";
			if ((b4 & 0x04) != 0) yield return "Offline dynamic data authentication failed on last transaction";
			if ((b4 & 0x02) != 0) yield return "Offline dynamic data authentication performed";
		}

		private static string AcName(int v) => v switch { 0 => "AAC", 1 => "TC", 2 => "ARQC", _ => "AAR" };

		private static IEnumerable<string> CvrVisa(string cvr)
		{
			if (cvr.Length < 8) yield break;
			int b2 = Convert.ToInt32(cvr.Substring(2, 2), 16), b3 = Convert.ToInt32(cvr.Substring(4, 2), 16), b4 = Convert.ToInt32(cvr.Substring(6, 2), 16);
			yield return $"Second GENERATE AC returned {AcName(b2 >> 6)}, first GENERATE AC returned {AcName((b2 >> 4) & 3)}";
			if ((b2 & 0x08) != 0) yield return "Issuer authentication performed and failed";
			if ((b2 & 0x04) != 0) yield return "Offline PIN verification performed";
			if ((b2 & 0x02) != 0) yield return "Offline PIN verification failed";
			if ((b2 & 0x01) != 0) yield return "Unable to go online";
			if ((b3 & 0x80) != 0) yield return "Last online transaction not completed";
			if ((b3 & 0x40) != 0) yield return "PIN try limit exceeded";
			if ((b3 & 0x20) != 0) yield return "Exceeded velocity checking counters";
			if ((b3 & 0x10) != 0) yield return "New card";
			if ((b3 & 0x08) != 0) yield return "Issuer authentication failed on last online transaction";
			if ((b3 & 0x04) != 0) yield return "Issuer authentication not performed after online authorisation";
			if ((b3 & 0x02) != 0) yield return "Application blocked by card because PIN try limit exceeded";
			if ((b3 & 0x01) != 0) yield return "Offline static data authentication failed on last transaction";
			yield return $"Issuer script commands processed: {b4 >> 4}";
			if ((b4 & 0x08) != 0) yield return "Issuer script processing failed on last transaction";
			if ((b4 & 0x04) != 0) yield return "Offline dynamic data authentication failed on last transaction";
			if ((b4 & 0x02) != 0) yield return "Offline dynamic data authentication performed";
			if ((b4 & 0x01) != 0) yield return "PIN verification command not received for PIN-expecting card";
		}

		private static IEnumerable<string> CvrMChip(string cvr)
		{
			if (cvr.Length < 12) yield break;
			int b1 = Convert.ToInt32(cvr.Substring(0, 2), 16), b2 = Convert.ToInt32(cvr.Substring(2, 2), 16), b3 = Convert.ToInt32(cvr.Substring(4, 2), 16), b4 = Convert.ToInt32(cvr.Substring(6, 2), 16);
			yield return $"Second GENERATE AC returned {AcName(b1 >> 6)}, first GENERATE AC returned {AcName((b1 >> 4) & 3)}";
			if ((b1 & 0x08) != 0) yield return "Date check failed";
			if ((b1 & 0x04) != 0) yield return "Offline PIN verification performed";
			if ((b1 & 0x02) != 0) yield return "Offline encrypted PIN verification performed";
			if ((b1 & 0x01) != 0) yield return "Offline PIN verification successful";
			if ((b2 & 0x80) != 0) yield return "DDA returned";
			if ((b2 & 0x40) != 0) yield return "Combined DDA/AC generation returned in first GENERATE AC";
			if ((b2 & 0x20) != 0) yield return "Combined DDA/AC generation returned in second GENERATE AC";
			if ((b2 & 0x10) != 0) yield return "Issuer authentication performed";
			if ((b2 & 0x08) != 0) yield return "CIAC-default skipped on CAT3";
			if ((b2 & 0x04) != 0) yield return "Offline change PIN result";
			yield return $"PIN try counter: {b3 >> 4}";
			if ((b3 & 0x08) != 0) yield return "Unable to go online";
			if ((b3 & 0x04) != 0) yield return "Offline PIN verification not performed";
			if ((b3 & 0x02) != 0) yield return "Offline PIN verification failed";
			if ((b3 & 0x01) != 0) yield return "PTL exceeded";
			if ((b4 & 0x80) != 0) yield return "International transaction";
			if ((b4 & 0x40) != 0) yield return "Domestic transaction";
			if ((b4 & 0x20) != 0) yield return "Terminal erroneously considers offline PIN OK";
			if ((b4 & 0x10) != 0) yield return "Lower consecutive offline limit exceeded";
			if ((b4 & 0x08) != 0) yield return "Upper consecutive offline limit exceeded";
			if ((b4 & 0x04) != 0) yield return "Lower cumulative offline limit exceeded";
			if ((b4 & 0x02) != 0) yield return "Upper cumulative offline limit exceeded";
			if ((b4 & 0x01) != 0) yield return "Go online on next transaction was set";
		}

		private static IEnumerable<string> CvrCcd(string cvr)
		{
			if (cvr.Length < 10) yield break;
			int b1 = Convert.ToInt32(cvr.Substring(0, 2), 16), b2 = Convert.ToInt32(cvr.Substring(2, 2), 16), b3 = Convert.ToInt32(cvr.Substring(4, 2), 16), b4 = Convert.ToInt32(cvr.Substring(6, 2), 16);
			yield return $"Second GENERATE AC returned {AcName(b1 >> 6)}, first GENERATE AC returned {AcName((b1 >> 4) & 3)}";
			if ((b1 & 0x08) != 0) yield return "CDA performed";
			if ((b1 & 0x04) != 0) yield return "Offline DDA performed";
			if ((b1 & 0x02) != 0) yield return "Issuer authentication not performed";
			if ((b1 & 0x01) != 0) yield return "Issuer authentication failed";
			yield return $"PIN try counter (low nibble): {b2 >> 4}";
			if ((b2 & 0x08) != 0) yield return "Offline PIN verification performed";
			if ((b2 & 0x04) != 0) yield return "Offline PIN verification failed";
			if ((b2 & 0x02) != 0) yield return "PIN try limit exceeded";
			if ((b2 & 0x01) != 0) yield return "Last online transaction not completed";
			if ((b3 & 0x80) != 0) yield return "Lower offline transaction count limit exceeded";
			if ((b3 & 0x40) != 0) yield return "Upper offline transaction count limit exceeded";
			if ((b3 & 0x20) != 0) yield return "Lower cumulative offline amount limit exceeded";
			if ((b3 & 0x10) != 0) yield return "Upper cumulative offline amount limit exceeded";
			if ((b3 & 0x08) != 0) yield return "Issuer discretionary bit 1";
			if ((b3 & 0x04) != 0) yield return "Issuer discretionary bit 2";
			if ((b3 & 0x02) != 0) yield return "Issuer discretionary bit 3";
			if ((b3 & 0x01) != 0) yield return "Issuer discretionary bit 4";
			yield return $"Successfully processed issuer scripts: {b4 >> 4}";
			if ((b4 & 0x08) != 0) yield return "Issuer script processing failed on last transaction";
			if ((b4 & 0x04) != 0) yield return "Offline data authentication failed on last transaction";
			if ((b4 & 0x02) != 0) yield return "Go online on next transaction was set";
			if ((b4 & 0x01) != 0) yield return "Unable to go online";
		}

		// qSPARC / RuPay 8-byte CVR, as MI Tool prints it.
		private static IEnumerable<string> CvrRuPay(string cvr)
		{
			if (cvr.Length < 16) yield break;
			int[] b = Enumerable.Range(0, 8).Select(i => Convert.ToInt32(cvr.Substring(i * 2, 2), 16)).ToArray();
			yield return $"Second GENERATE AC returned {AcName(b[0] >> 6)}, first GENERATE AC returned {AcName((b[0] >> 4) & 3)}";
			if ((b[0] & 0x08) != 0) yield return "CDA performed";
			if ((b[0] & 0x04) != 0) yield return "qDDA signature returned";
			if ((b[0] & 0x02) != 0) yield return "Issuer authentication not performed";
			if ((b[0] & 0x01) != 0) yield return "Issuer authentication failed";
			yield return $"PIN try counter (low nibble): {b[1] >> 4}";
			if ((b[1] & 0x08) != 0) yield return "Offline PIN verification performed";
			if ((b[1] & 0x04) != 0) yield return "Offline PIN verification failed";
			if ((b[1] & 0x02) != 0) yield return "PIN try limit exceeded";
			if ((b[1] & 0x01) != 0) yield return "Last online transaction not completed";
			if ((b[2] & 0x80) != 0) yield return "Issuer authentication failed in previous transaction";
			if ((b[2] & 0x40) != 0) yield return "Issuer authentication not performed in previous transaction";
			if ((b[2] & 0x20) != 0) yield return "Go online on next transaction";
			if ((b[2] & 0x10) != 0) yield return "Balance limit exceeded";
			if ((b[2] & 0x08) != 0) yield return "Match found in additional check table";
			if ((b[2] & 0x04) != 0) yield return "Application blocked by issuer via CSU processing";
			if ((b[2] & 0x02) != 0) yield return "Void original and current transaction data mismatch";
			if ((b[2] & 0x01) != 0) yield return "Unable to go online in previous transaction";
			yield return $"Script counter (successfully processed scripts): {b[3] >> 4}";
			if ((b[3] & 0x08) != 0) yield return "Issuer script processing failed on previous transaction";
			if ((b[3] & 0x04) != 0) yield return "Offline data authentication failed";
			if ((b[3] & 0x01) != 0) yield return "Unable to go online";
			if ((b[4] & 0x80) != 0) yield return "Transaction type not supported";
			if ((b[6] & 0x08) != 0) yield return "Service update failed";
			if ((b[7] & 0x80) != 0) yield return "Service signature failed";
			if ((b[7] & 0x40) != 0) yield return "Service summary failed";
			for (int i = 4; i < 8; i++) if (b[i] != 0) yield return $"CVR byte {i + 1} = {b[i]:X2} (proprietary bits set)";
		}

		// Application Control (DF13) of the qSPARC / RuPay applet, as MI Tool decodes it.
		public static IEnumerable<string> ApplicationControlRuPay(string df13)
		{
			if (df13.Length < 16) yield break;
			int[] b = Enumerable.Range(0, 8).Select(i => Convert.ToInt32(df13.Substring(i * 2, 2), 16)).ToArray();
			string[][] names =
			{
				new[] { "Issuer authentication is mandatory", "Plaintext offline PIN supported", "Enciphered offline PIN supported", "8-byte MAC in script commands", "Session key derivation method (RuPay proprietary)", "ARPC method 2", "Use ICC unpredictable number as PRMicc (DF49)", "Issuer proxy enabled" },
				new[] { "Valid at offline terminals", "Valid at transit terminals", "RFU", "Skip velocity check for offline-only 9X terminals", "Global wallet enabled", "RFU", "RFU", "RFU" },
				new[] { "Host compatibility version", "", "", "", "", "", "", "" },
				new[] { "Transaction recovery enabled", "Service feature enabled", "Velocity check enabled", "CVM limit check enabled", "CIAC decline (transit) enabled", "Additional check table enabled", "Logging", "RFU" },
				new[] { "Service compatibility version", "", "", "", "RFU", "", "", "" },
				new[] { "Service partial write enabled", "Offline PIN verification on contactless enabled", "RFU", "", "", "", "", "" },
				new[] { "Money add transaction supported (offline)", "Void transaction supported (offline)", "RFU", "", "", "", "", "" },
				new[] { "Format 1 for issuer script", "RFU", "", "", "", "", "", "" },
			};
			for (int i = 0; i < 8; i++)
				for (int bit = 7; bit >= 0; bit--)
				{
					if ((b[i] & (1 << bit)) == 0) continue;
					string n = names[i][7 - bit];
					yield return $"Byte {i + 1} bit {bit + 1}: {(string.IsNullOrEmpty(n) ? "proprietary" : n)}";
				}
		}
	}
}
