namespace TLV_Parser
{
	// Card response status words (SW1 SW2): ISO/IEC 7816-4, EMV Book 1 and 3,
	// GlobalPlatform (secure channel, card content management) and EMV CPS
	// personalisation. Each entry gives the meaning, which commands return it,
	// the likely cause and what to do. Patterns cover the codes that carry a
	// number: 61XX, 6CXX, 63CX, 9FXX.
	public sealed class StatusWord
	{
		public string Code = "", Category = "", Meaning = "", Commands = "", Cause = "", Action = "", Source = "";
		public bool IsPattern => Code.Contains('X');
		public bool Matches(string sw) => Code.Length == 4 && sw.Length == 4 && Enumerable.Range(0, 4).All(i => Code[i] == 'X' || char.ToUpperInvariant(Code[i]) == char.ToUpperInvariant(sw[i]));
	}

	public static class StatusWords
	{
		public const string Success = "Success", Warning = "Warning (processing completed)", ExecError = "Execution error", CheckError = "Checking error (command refused)";

		private static StatusWord W(string code, string cat, string meaning, string commands, string cause, string action, string source = "ISO 7816-4")
			=> new() { Code = code, Category = cat, Meaning = meaning, Commands = commands, Cause = cause, Action = action, Source = source };

		public static readonly IReadOnlyList<StatusWord> All = new List<StatusWord>
		{
			// ── 90 / 61 / 9F: success ─────────────────────────────────────
			W("9000", Success, "Normal processing: the command completed successfully.", "All commands", "—", "None needed."),
			W("61XX", Success, "Normal processing: XX more bytes of response data are available.", "Any command over T=0", "The card has response data waiting (T=0 protocol).", "Send GET RESPONSE (00 C0 00 00 XX) to fetch the data. The tool does this automatically."),
			W("9FXX", Success, "Normal processing: XX bytes of response data are available (GSM / SIM convention).", "SIM / telecom applets", "A telecom application has data waiting.", "Send GET RESPONSE with Le = XX.", "ETSI TS 102 221"),

			// ── 62 / 63: warnings ─────────────────────────────────────────
			W("6200", Warning, "No information given; the state of non-volatile memory is unchanged.", "Various", "Card-specific warning.", "Check the response data and the card documentation."),
			W("6281", Warning, "Part of the returned data may be corrupted.", "READ RECORD, READ BINARY, GET DATA", "A memory error on the returned data.", "Read again; if it repeats the card memory may be damaged."),
			W("6282", Warning, "End of file or record reached before reading Le bytes.", "READ BINARY, READ RECORD", "Fewer bytes are available than requested.", "Use the data returned; adjust Le."),
			W("6283", Warning, "Selected file or application invalidated (blocked).", "SELECT", "The application is blocked (APPLICATION BLOCK was applied, or a risk rule blocked it).", "A terminal must not use a blocked application. Unblock it with an APPLICATION UNBLOCK issuer script, or select another application.", "ISO 7816-4 / EMV Book 1"),
			W("6284", Warning, "FCI not formatted according to ISO 7816-4.", "SELECT", "The file control information is malformed.", "Check the FCI personalisation (DGI 9102 / 9103)."),
			W("6285", Warning, "Selected file in termination state.", "SELECT", "The file or application is terminated.", "The application cannot be used; personalise a new card."),
			W("6286", Warning, "No input data available from a sensor on the card.", "Biometric / sensor commands", "No sensor data.", "Repeat the operation."),
			W("6300", Warning, "No information given; non-volatile memory has changed.", "VERIFY, EXTERNAL AUTHENTICATE", "Verification or authentication failed without a counter.", "Check the PIN, cryptogram or key used."),
			W("6381", Warning, "File filled up by the last write.", "UPDATE / WRITE", "The file is now full.", "No further writes possible to this file."),
			W("63CX", Warning, "Verification failed; X tries remaining (counter).", "VERIFY (offline PIN), EXTERNAL AUTHENTICATE (GlobalPlatform)", "The PIN or authentication value was wrong; the card's try counter now shows X.", "Check the PIN or key. At 0 tries the PIN or key is blocked (6983). For a PIN, a PIN UNBLOCK script resets the counter.", "ISO 7816-4 / EMV Book 3"),

			// ── 64 / 65 / 66: execution errors ───────────────────────────
			W("6400", ExecError, "Execution error: state of non-volatile memory unchanged.", "Various", "Internal card error.", "Repeat; if it persists the card or applet is faulty."),
			W("6401", ExecError, "Immediate response required by the card.", "Various", "The card needs an immediate action.", "Check the card documentation."),
			W("6500", ExecError, "Execution error: non-volatile memory changed.", "Write commands, STORE DATA", "The write partly happened.", "Check the data written; repeat the personalisation step."),
			W("6581", ExecError, "Memory failure.", "Write commands, STORE DATA, PUT DATA", "A non-volatile memory write failed.", "The card may be damaged; try another card."),
			W("6600", ExecError, "Security-related issue.", "Various", "A security error on the card.", "Check keys and the secure channel."),

			// ── 67 / 68 / 69: checking errors ────────────────────────────
			W("6700", CheckError, "Wrong length (Lc or Le is wrong).", "Any command", "The data length in the command does not match what the card expects (for example a CDOL or PDOL filled with the wrong number of bytes).", "Check Lc and the data built from the PDOL / CDOL / DDOL; the lengths must match the DOL exactly."),
			W("6800", CheckError, "Functions in CLA not supported.", "Any command", "The class byte uses a function the card lacks.", "Check the CLA byte."),
			W("6881", CheckError, "Logical channel not supported.", "Any command", "The CLA asks for a logical channel the card does not have.", "Use channel 0."),
			W("6882", CheckError, "Secure messaging not supported.", "Commands with secure messaging", "The card does not support secure messaging here.", "Send the command without secure messaging, or check the CLA."),
			W("6883", CheckError, "Last command of the chain expected.", "Chained commands", "Command chaining was not completed.", "Send the final command of the chain."),
			W("6884", CheckError, "Command chaining not supported.", "Chained commands", "The card does not support chaining.", "Send the data in one command."),
			W("6900", CheckError, "Command not allowed: no information given.", "Various", "The command is not allowed now.", "Check the command order and the card state."),
			W("6981", CheckError, "Command incompatible with the file structure.", "READ RECORD, READ BINARY", "The file type does not support this command.", "Use the right command for the file (record vs binary)."),
			W("6982", CheckError, "Security status not satisfied.", "READ RECORD, PUT DATA, STORE DATA, issuer scripts, GlobalPlatform commands", "The access condition is not met: a PIN, secure channel or MAC is required first, or the issuer script MAC was wrong.", "Open the secure channel / verify first. For an issuer script, check the IMK-SMI, the session key derivation and the MAC length.", "ISO 7816-4 / EMV / GlobalPlatform"),
			W("6983", CheckError, "Authentication method blocked (PIN or key try limit exceeded).", "VERIFY, EXTERNAL AUTHENTICATE, INITIALIZE UPDATE", "The PIN try counter or key counter reached 0.", "For a PIN: send a PIN UNBLOCK issuer script with the IMK-SMI / SMC. For a GlobalPlatform key: the key set is blocked; the card may need replacing.", "ISO 7816-4 / EMV / GlobalPlatform"),
			W("6984", CheckError, "Referenced data invalidated (reversibly blocked).", "VERIFY, GET CHALLENGE, GENERATE AC", "The PIN or data object is blocked or not usable.", "Unblock with the issuer script, or check that the data object is personalised.", "ISO 7816-4 / EMV"),
			W("6985", CheckError, "Conditions of use not satisfied.", "GENERATE AC, GET PROCESSING OPTIONS, EXTERNAL AUTHENTICATE, issuer scripts", "The command came at the wrong moment in the transaction (for example a second GENERATE AC without a first, GPO repeated, EXTERNAL AUTHENTICATE twice) or the application is blocked.", "Follow the EMV command order: SELECT, GPO, READ RECORD, GENERATE AC, (EXTERNAL AUTHENTICATE), GENERATE AC. Restart the transaction with a new SELECT.", "ISO 7816-4 / EMV Book 3"),
			W("6986", CheckError, "Command not allowed: no current EF.", "READ RECORD, READ BINARY", "No file is selected.", "SELECT the application or file first."),
			W("6987", CheckError, "Expected secure messaging data objects missing.", "Secure messaging commands", "The MAC or other SM objects are missing.", "Add the secure messaging objects (MAC) to the command."),
			W("6988", CheckError, "Incorrect secure messaging data objects (wrong MAC).", "Issuer scripts (PIN CHANGE / UNBLOCK, APPLICATION BLOCK / UNBLOCK, PUT DATA, UPDATE RECORD), GlobalPlatform secure channel commands, STORE DATA", "The MAC in the command does not verify on the card: wrong IMK-SMI (or secure channel key), wrong session key derivation (ATC, EMV CSK vs M/Chip SKD), wrong MAC length, MAC input not built exactly as the card expects, or the command was sent after a different ATC.", "Check the IMK-SMI and the key derivation for this card (PAN, PSN), the session key method and ATC, the MAC padding and length (4 or 8 bytes), and that the script follows the GENERATE AC whose ATC was used. For GlobalPlatform, check the KMC / session keys and the security level.", "ISO 7816-4 / EMV / GlobalPlatform"),

			// ── 6A / 6B / 6C / 6D / 6E / 6F ──────────────────────────────
			W("6A00", CheckError, "Wrong parameters P1 P2: no information given.", "Various", "P1 or P2 is wrong.", "Check P1 and P2."),
			W("6A80", CheckError, "Incorrect parameters in the command data field.", "STORE DATA, PUT DATA, GPO, VERIFY, issuer scripts", "The data field is malformed (for example a PDOL not wrapped in tag 83, a DGI with the wrong length, an invalid PIN block).", "Check the data field format: 83 template for GPO, DGI lengths for STORE DATA, PIN block format for VERIFY."),
			W("6A81", CheckError, "Function not supported.", "Various", "The card does not support this function (for example INTERNAL AUTHENTICATE on a card without DDA).", "Check the AIP and the card's capabilities; do not send the command."),
			W("6A82", CheckError, "File or application not found.", "SELECT, READ RECORD", "The AID / file does not exist on the card (for example no PSE on a contact card, or an AID the card lacks).", "Try PPSE or PSE, or select the application by its AID; check the AID list."),
			W("6A83", CheckError, "Record not found.", "READ RECORD", "The record number does not exist in that SFI.", "Check the AFL; a full read stops a file at its first missing record."),
			W("6A84", CheckError, "Not enough memory space in the file.", "STORE DATA, PUT DATA, CREATE", "The file or applet memory is full.", "Check the applet's memory allocation (install parameters)."),
			W("6A85", CheckError, "Lc inconsistent with TLV structure.", "STORE DATA, PUT DATA", "The TLV data does not match Lc.", "Recompute the lengths inside the data."),
			W("6A86", CheckError, "Incorrect parameters P1 P2.", "Various", "P1 / P2 not valid for this command (for example READ RECORD with a wrong SFI coding).", "Check P1 and P2 coding."),
			W("6A87", CheckError, "Lc inconsistent with P1 P2.", "Various", "The data length does not fit P1 / P2.", "Check Lc against P1 / P2."),
			W("6A88", CheckError, "Referenced data or reference data not found.", "GET DATA, PUT DATA, GlobalPlatform", "The data object (tag) or key is not on the card (for example GET DATA 9F17 on a card without offline PIN).", "Normal for optional objects; otherwise personalise the object or key."),
			W("6A89", CheckError, "File already exists.", "CREATE FILE", "The file is already there.", "Delete it first or use it."),
			W("6A8A", CheckError, "DF name already exists.", "CREATE / INSTALL", "The application name is already present.", "Delete the existing instance first."),
			W("6B00", CheckError, "Wrong parameters P1 P2 (offset outside the file).", "READ BINARY, READ RECORD", "The offset or record number is out of range.", "Check P1 / P2."),
			W("6CXX", CheckError, "Wrong Le: the exact length is XX.", "Any command with Le over T=0", "The expected length in the command is wrong; the card tells the right one.", "Resend the same command with Le = XX. The tool does this automatically."),
			W("6D00", CheckError, "Instruction code not supported or invalid.", "Any command", "The card or applet does not know this INS (for example INTERNAL AUTHENTICATE on a contactless-only applet, or a scheme command on another scheme's card).", "Check that the command belongs to this application and interface."),
			W("6E00", CheckError, "Class not supported.", "Any command", "The CLA byte is wrong (for example 80 vs 00, or 84 for secure messaging).", "Use the CLA the specification gives for the command."),
			W("6F00", CheckError, "No precise diagnosis (technical problem).", "Any command", "An internal error in the card or applet.", "Repeat; if it persists the applet or card is faulty."),

			// ── GlobalPlatform / CPS personalisation ─────────────────────
			W("6438", ExecError, "Imported data or key not valid (GlobalPlatform).", "PUT KEY, STORE DATA", "The key or data block is not accepted.", "Check the key encryption (DEK) and the key check value.", "GlobalPlatform"),
		};

		// The entry for one status word: an exact code first, then a pattern
		// (61XX, 6CXX, 63CX, 9FXX), else the ISO class of SW1.
		public static StatusWord? Find(string sw)
		{
			sw = (sw ?? "").Trim().Replace(" ", "").ToUpperInvariant();
			if (sw.Length != 4 || !HexUtil.IsHex(sw)) return null;
			return All.FirstOrDefault(w => !w.IsPattern && w.Code == sw) ?? All.FirstOrDefault(w => w.IsPattern && w.Matches(sw)) ?? Class(sw);
		}

		// SW1 alone tells the class of a code no table lists.
		private static StatusWord Class(string sw)
		{
			string sw1 = sw.Substring(0, 2);
			var (cat, meaning) = sw1 switch
			{
				"62" => (Warning, "Warning: state of non-volatile memory unchanged (SW2 is card-specific)."),
				"63" => (Warning, "Warning: state of non-volatile memory changed (SW2 is card-specific)."),
				"64" => (ExecError, "Execution error: non-volatile memory unchanged (SW2 is card-specific)."),
				"65" => (ExecError, "Execution error: non-volatile memory changed (SW2 is card-specific)."),
				"66" => (ExecError, "Execution error: security-related (SW2 is card-specific)."),
				"67" => (CheckError, "Wrong length."),
				"68" => (CheckError, "Functions in CLA not supported (SW2 is card-specific)."),
				"69" => (CheckError, "Command not allowed (SW2 is card-specific)."),
				"6A" => (CheckError, "Wrong parameters P1 P2 (SW2 is card-specific)."),
				"6B" => (CheckError, "Wrong parameters P1 P2."),
				"6D" => (CheckError, "Instruction code not supported."),
				"6E" => (CheckError, "Class not supported."),
				"6F" => (CheckError, "No precise diagnosis."),
				"90" => (Success, "Success with a proprietary SW2."),
				_ => ("Unknown", "Not an ISO 7816-4 status word (SW1 should be 61-6F or 90-9F).")
			};
			return W(sw, cat, meaning, "—", "Not in the table: the meaning comes from the SW1 class only.", "Check the card or applet documentation for this exact code.", "ISO 7816-4 (class of SW1)");
		}

		// Short text for traces and reports.
		public static string Short(string sw)
		{
			var w = Find(sw);
			if (w == null) return "error";
			string m = w.Meaning.Split(new[] { ". ", ": " }, 2, StringSplitOptions.None)[0].TrimEnd('.');
			if (w.Code == "63CX") return $"verification failed, {sw[3]} tries left";
			if (w.Code == "61XX") return $"{Convert.ToInt32(sw.Substring(2), 16)} bytes available";
			if (w.Code == "6CXX") return $"wrong Le, exact length {Convert.ToInt32(sw.Substring(2), 16)}";
			return char.ToLowerInvariant(m[0]) + m.Substring(1);
		}

		// The pattern entry with XX / X replaced by the actual value.
		public static string Explain(StatusWord w, string sw)
		{
			sw = sw.ToUpperInvariant();
			string t = w.Meaning;
			if (w.Code is "61XX" or "6CXX" or "9FXX") t = t.Replace("XX", $"{sw.Substring(2)} ({Convert.ToInt32(sw.Substring(2), 16)} bytes)").Replace("the exact length is", "the exact length is");
			if (w.Code == "63CX") t = t.Replace("X tries", $"{Convert.ToInt32(sw.Substring(3), 16)} tries");
			return t;
		}
	}
}
