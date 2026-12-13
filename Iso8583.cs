using System.Text;

namespace TLV_Parser
{
	// One data element of an ISO 8583 message, as shown: the PAN and track 2
	// masked (8 + 4), the PIN block never shown.
	public sealed record IsoField(int De, string Name, string Format, string Value, string Note = "")
	{
		public List<(string Tag, string Name, string Value)> Tlv { get; init; } = new();
	}

	public sealed class IsoMessage
	{
		public string Mti = "", Title = "", Direction = "", Note = "";
		public readonly List<IsoField> Fields = new();

		public bool HasSecondary => Fields.Any(f => f.De > 64);

		// Bit 1 marks the secondary bitmap; bit n is set when DE n is present.
		public IReadOnlyList<int> Bits => (HasSecondary ? new[] { 1 } : Array.Empty<int>()).Concat(Fields.Select(f => f.De)).Distinct().OrderBy(b => b).ToList();

		public string PrimaryBitmap => BitmapHex(1, 64);
		public string SecondaryBitmap => HasSecondary ? BitmapHex(65, 128) : "";
		public string BitmapHexAll => PrimaryBitmap + SecondaryBitmap;

		private string BitmapHex(int from, int to)
		{
			var bytes = new byte[8];
			foreach (int b in Bits.Where(b => b >= from && b <= to))
			{
				int i = b - from;
				bytes[i / 8] |= (byte)(0x80 >> (i % 8));
			}
			return HexUtil.Hex(bytes);
		}

		public void Add(int de, string value, string note = "") => Fields.Add(new IsoField(de, Iso8583.Name(de), Iso8583.Format(de), value, note));
	}

	// The terminal's host messages, built the way an ISO 8583 (1987) acquirer
	// interface carries them: authorisation (0100/0110), financial (0200/0210),
	// advice (0220/0230) and reversal (0400/0410). The host is the test host
	// inside the app; nothing is sent over a network.
	public static class Iso8583
	{
		private static int _stan;
		public static string NextStan() => (Interlocked.Increment(ref _stan) % 1000000).ToString("D6");

		public static string Name(int de) => de switch
		{
			2 => "Primary account number (PAN)", 3 => "Processing code", 4 => "Amount, transaction", 7 => "Transmission date and time (UTC)",
			11 => "System trace audit number (STAN)", 12 => "Time, local transaction", 13 => "Date, local transaction", 14 => "Date, expiration",
			18 => "Merchant category code", 22 => "POS entry mode", 23 => "Card sequence number (PSN)", 25 => "POS condition code",
			35 => "Track 2 equivalent data", 37 => "Retrieval reference number", 38 => "Authorisation code", 39 => "Response code",
			41 => "Card acceptor terminal ID", 42 => "Card acceptor ID (merchant)", 43 => "Card acceptor name / location",
			49 => "Currency code, transaction", 52 => "PIN data (PIN block)", 54 => "Additional amounts", 55 => "ICC data (EMV)",
			90 => "Original data elements", _ => $"DE {de}"
		};

		public static string Format(int de) => de switch
		{
			2 => "n..19 LLVAR", 3 => "n 6", 4 => "n 12", 7 => "n 10", 11 => "n 6", 12 => "n 6", 13 => "n 4", 14 => "n 4", 18 => "n 4",
			22 => "n 3", 23 => "n 3", 25 => "n 2", 35 => "z..37 LLVAR", 37 => "an 12", 38 => "an 6", 39 => "an 2", 41 => "ans 8",
			42 => "ans 15", 43 => "ans 40", 49 => "n 3", 52 => "b 64", 54 => "an..120 LLLVAR", 55 => "b..255 LLLVAR", 90 => "n 42", _ => ""
		};

		public static string ResponseText(string rc) => rc switch
		{
			"00" => "Approved", "05" => "Do not honour", "12" => "Invalid transaction", "13" => "Invalid amount", "14" => "Invalid card number",
			"41" => "Lost card, pick up", "43" => "Stolen card, pick up", "51" => "Insufficient funds", "54" => "Expired card", "55" => "Incorrect PIN",
			"57" => "Transaction not permitted to cardholder", "61" => "Exceeds withdrawal amount limit", "62" => "Restricted card",
			"75" => "Allowable number of PIN tries exceeded", "91" => "Issuer unavailable",
			"Y1" => "Offline approved (by the card)", "Y3" => "Unable to go online, approved offline", "Z1" => "Offline declined (by the card)",
			"Z3" => "Unable to go online, declined offline", _ => ""
		};

		// Financial message (0200) for types that move money at once; authorisation (0100) for the rest.
		public static bool Financial(TxnType t) => t is TxnType.Purchase or TxnType.Cash or TxnType.Cashback or TxnType.QuasiCash or TxnType.Deposit or TxnType.Refund;

		public static string Mcc(TxnType t) => t switch { TxnType.Cash => "6010", TxnType.QuasiCash => "6051", _ => "5999" };

		public static List<IsoMessage> Build(TerminalOutcome o)
		{
			var list = new List<IsoMessage>();
			var req = o.Request;
			if (o.Stan.Length == 0) o.Stan = NextStan();
			if (o.Rrn.Length == 0) o.Rrn = $"{o.When.Year % 10}{o.When.DayOfYear:D3}{o.When:HH}{o.Stan}";

			if (req.Type == TxnType.Void && req.Original is { } orig) { Reversal(list, o, orig, "Void: reversal of the original transaction"); return list; }
			if (req.Type == TxnType.Completion && req.Original is { } pre) { Completion(list, o, pre); return list; }

			var t = o.Txn;
			if (t == null || t.Cid1.Length < 2)
			{
				o.HostNote = "No host message: the card transaction stopped before the terminal had a cryptogram to send.";
				return list;
			}
			string cid = t.Cid1.Substring(0, 1);
			if (req.Type == TxnType.Refund)
			{
				var rq = Request(o, "0200", "Refund (financial request, the card's AAC in DE 55)");
				list.Add(rq);
				list.Add(Response(o, rq, "0210", o.Approved ? "00" : "05", withAuth: o.Approved));
				return list;
			}
			if (cid == "0")
			{
				o.HostNote = "No host message: the card declined offline (AAC, Z1). Nothing is sent online; some acquirers upload declines in the batch.";
				return list;
			}
			if (cid == "4")
			{
				var adv = Request(o, "0220", "Advice: transaction approved offline by the card (TC), sent to the host afterwards");
				adv.Add(39, "Y1", ResponseText("Y1"));
				list.Add(adv);
				list.Add(Response(o, adv, "0230", "00", withAuth: false, note: "Advice acknowledged"));
				return list;
			}

			// ARQC: the card asked to go online.
			string mti = Financial(req.Type) ? "0200" : "0100";
			var request = Request(o, mti, Financial(req.Type) ? "Financial transaction request" : "Authorisation request");
			list.Add(request);
			if (t.NoIssuerKeys)
			{
				list.Add(new IsoMessage
				{
					Mti = "—", Title = "No response", Direction = "HOST → TERMINAL",
					Note = $"Host unavailable (no issuer keys for this BIN): the request timed out, so the terminal completed with {o.ResponseCode} ({ResponseText(o.ResponseCode)}) using the second GENERATE AC."
				});
				return list;
			}
			string rc = o.ResponseCode.Length == 2 && o.ResponseCode.All(char.IsLetterOrDigit) && !o.ResponseCode.StartsWith("Y") && !o.ResponseCode.StartsWith("Z") ? o.ResponseCode : "05";
			list.Add(Response(o, request, mti == "0200" ? "0210" : "0110", rc, withAuth: rc == "00", withIcc: true));

			// The host approved but the card refused to complete: the terminal reverses.
			if (rc == "00" && t.Cid2.StartsWith("0"))
				Reversal(list, o, o, "Reversal: the card declined at completion (AAC on the second GENERATE AC) after the host approved", sameStan: false);
			return list;
		}

		// ── messages ──────────────────────────────────────────────────────
		private static IsoMessage Request(TerminalOutcome o, string mti, string title)
		{
			var req = o.Request;
			var t = o.Txn!;
			var r = t.Read;
			var img = r.Image;
			var m = new IsoMessage { Mti = mti, Title = title, Direction = "TERMINAL → HOST" };
			string pan = img?.PanDigits ?? "";
			if (pan.Length > 0) m.Add(2, Sensitive.Pan(pan), $"{pan.Length} digits; masked here, the message carries the full PAN");
			m.Add(3, ProcessingCode(req.Type), ProcessingText(req.Type));
			long amount = TerminalEngine.NeedsAmount(req.Type) ? o.Total : 0;
			m.Add(4, amount.ToString("D12"), TerminalEngine.Money(amount, req.Currency));
			AddTimes(m, o);
			if (img?.First("5F24") is { Length: >= 4 } exp) m.Add(14, exp.Substring(0, 4), "YYMM");
			m.Add(18, Mcc(req.Type), Mcc(req.Type) switch { "6010" => "manual cash disbursement", "6051" => "quasi-cash", _ => "miscellaneous retail (test)" });
			bool cl = o.Entry.StartsWith("CONTACTLESS");
			m.Add(22, cl ? "071" : "051", (cl ? "07 contactless chip" : "05 chip read") + ", 1 terminal can accept PINs");
			if ((img?.Psn ?? r.Image?.First("5F34")) is { Length: 2 } psn) m.Add(23, "0" + psn);
			m.Add(25, "00", "normal presentment");
			if (img?.First("57") is { Length: > 0 } t2) m.Add(35, Sensitive.Value("57", t2), "PAN masked; separator D, expiry, service code, discretionary data");
			m.Add(37, o.Rrn);
			m.Add(41, req.TerminalId.PadRight(8).Substring(0, 8));
			m.Add(42, "TESTMERCHANT001");
			m.Add(43, $"{"TLV PARSER TEST MERCHANT",-25}{"TEST CITY",-13}{CountryAlpha(req.Country)}");
			m.Add(49, Currency3(req.Currency), TransactionReport.CurrencyText(req.Currency));
			if (o.HostPin.Length > 0 && o.HostPin != "BYPASSED")
				m.Add(52, "•••••••••••••••• (8 bytes)", "encrypted PIN block (ISO 9564 format 0) under the terminal PIN key; never shown");
			if (req.Type == TxnType.Cashback && req.CashbackMinor > 0)
				m.Add(54, $"0040{Currency3(req.Currency)}D{req.CashbackMinor:D12}", "account 00, type 40 cashback, " + TerminalEngine.Money(req.CashbackMinor, req.Currency));
			var icc = IccRequest(o);
			m.Fields.Add(new IsoField(55, Name(55), Format(55), Tlv(icc), $"{Tlv(icc).Length / 2} bytes, {icc.Count} EMV tags") { Tlv = icc });
			return m;
		}

		private static IsoMessage Response(TerminalOutcome o, IsoMessage request, string mti, string rc, bool withAuth, bool withIcc = false, string note = "")
		{
			var t = o.Txn;
			var m = new IsoMessage { Mti = mti, Title = mti switch { "0110" => "Authorisation response", "0210" => "Financial transaction response", "0230" => "Advice response", "0410" => "Reversal response", _ => "Response" }, Direction = "HOST → TERMINAL", Note = note };
			foreach (int de in new[] { 2, 3, 4, 7, 11, 12, 13, 37, 41, 49 })
				if (request.Fields.FirstOrDefault(f => f.De == de) is { } f) m.Fields.Add(f);
			if (withAuth && o.AuthCode.Length > 0) m.Add(38, o.AuthCode, "approval code from the host");
			m.Add(39, rc, ResponseText(rc));
			if (rc == "00" && o.Request.Type == TxnType.Balance && o.Issuer?.Card is { } card)
				m.Add(54, $"00{"02"}{Currency3(card.Currency)}C{card.Available:D12}", $"account 00, type 02 available balance, credit {TerminalEngine.Money(card.Available, card.Currency)}");
			if (withIcc && t != null)
			{
				var icc = new List<(string, string, string)>();
				if (t.IssuerAuthData.Length > 0) icc.Add(("91", "Issuer authentication data (ARPC + ARC / CSU)", t.IssuerAuthData));
				if (t.Script.Length > 0) icc.Add((t.ScriptTag, t.ScriptTag == "71" ? "Issuer script template 1" : "Issuer script template 2", "86" + Len(t.Script) + t.Script));
				if (icc.Count > 0) m.Fields.Add(new IsoField(55, Name(55), Format(55), Tlv(icc), $"{Tlv(icc).Length / 2} bytes") { Tlv = icc });
			}
			return m;
		}

		private static void Reversal(List<IsoMessage> list, TerminalOutcome o, TerminalOutcome orig, string title, bool sameStan = true)
		{
			var m = new IsoMessage { Mti = "0400", Title = title, Direction = "TERMINAL → HOST" };
			if (orig.MaskedPan.Length > 0) m.Add(2, orig.MaskedPan, "masked here, the message carries the full PAN");
			m.Add(3, ProcessingCode(orig.Request.Type), ProcessingText(orig.Request.Type));
			m.Add(4, orig.Total.ToString("D12"), TerminalEngine.Money(orig.Total, orig.Request.Currency));
			AddTimes(m, o);
			m.Add(37, orig.Rrn.Length > 0 ? orig.Rrn : o.Rrn, "of the original transaction");
			if (orig.AuthCode.Length > 0) m.Add(38, orig.AuthCode, "of the original transaction");
			m.Add(41, o.Request.TerminalId.PadRight(8).Substring(0, 8));
			m.Add(42, "TESTMERCHANT001");
			m.Add(49, Currency3(orig.Request.Currency), TransactionReport.CurrencyText(orig.Request.Currency));
			string origMti = Financial(orig.Request.Type) ? "0200" : "0100";
			m.Add(90, $"{origMti}{(orig.Stan.Length > 0 ? orig.Stan : o.Stan)}{orig.When.ToUniversalTime():MMddHHmmss}{new string('0', 11)}{new string('0', 11)}",
				$"original MTI {origMti}, STAN {(orig.Stan.Length > 0 ? orig.Stan : o.Stan)}, date/time {orig.When.ToUniversalTime():MMdd HHmmss}, acquirer and forwarding IDs zero");
			list.Add(m);
			string rc = ReferenceEquals(o, orig) || o.Approved ? "00" : o.ResponseCode.Length == 2 ? o.ResponseCode : "12";
			list.Add(Response(o, m, "0410", rc, withAuth: false));
		}

		private static void Completion(List<IsoMessage> list, TerminalOutcome o, TerminalOutcome pre)
		{
			var m = new IsoMessage { Mti = "0220", Title = "Advice: completion of the pre-authorisation", Direction = "TERMINAL → HOST" };
			if (pre.MaskedPan.Length > 0) m.Add(2, pre.MaskedPan, "masked here, the message carries the full PAN");
			m.Add(3, "000000", "purchase (completion)");
			m.Add(4, o.Request.AmountMinor.ToString("D12"), TerminalEngine.Money(o.Request.AmountMinor, pre.Request.Currency));
			AddTimes(m, o);
			m.Add(37, o.Rrn);
			if (pre.AuthCode.Length > 0) m.Add(38, pre.AuthCode, "of the pre-authorisation");
			m.Add(41, o.Request.TerminalId.PadRight(8).Substring(0, 8));
			m.Add(42, "TESTMERCHANT001");
			m.Add(49, Currency3(pre.Request.Currency), TransactionReport.CurrencyText(pre.Request.Currency));
			m.Add(90, $"0100{(pre.Stan.Length > 0 ? pre.Stan : "000000")}{pre.When.ToUniversalTime():MMddHHmmss}{new string('0', 22)}", $"original MTI 0100, STAN {pre.Stan}");
			list.Add(m);
			list.Add(Response(o, m, "0230", o.Approved ? "00" : o.ResponseCode.Length == 2 ? o.ResponseCode : "12", withAuth: false));
		}

		// ── DE 55 content: what the card returned and what the terminal used ──
		private static List<(string Tag, string Name, string Value)> IccRequest(TerminalOutcome o)
		{
			var t = o.Txn!;
			var r = t.Read;
			var img = r.Image;
			var term = o.Options.Terminal;
			var l = new List<(string, string, string)>();
			void Add(string tag, string name, string? v) { if (!string.IsNullOrEmpty(v) && HexUtil.IsHex(v) && v.Length % 2 == 0) l.Add((tag, name, v.ToUpperInvariant())); }
			Add("9F26", "Application cryptogram", t.Arqc);
			Add("9F27", "Cryptogram information data", t.Cid1);
			Add("9F10", "Issuer application data", t.Iad1);
			Add("9F37", "Unpredictable number", r.Un);
			Add("9F36", "Application transaction counter", t.Atc);
			Add("95", "Terminal verification results", t.Tvr1.Length > 0 ? t.Tvr1 : r.Tvr);
			Add("9A", "Transaction date", o.When.ToString("yyMMdd"));
			Add("9C", "Transaction type", TerminalEngine.TypeCode(o.Request.Type));
			Add("9F02", "Amount, authorised", o.Options.Amount);
			Add("5F2A", "Transaction currency code", o.Request.Currency);
			Add("82", "Application interchange profile", r.Aip.Length > 0 ? r.Aip : img?.Aip);
			Add("9F1A", "Terminal country code", o.Request.Country);
			Add("9F34", "CVM results", t.CvmResults.Length > 0 ? t.CvmResults : null);
			Add("9F33", "Terminal capabilities", term.GetValueOrDefault("9F33"));
			Add("9F35", "Terminal type", term.GetValueOrDefault("9F35"));
			Add("9F09", "Application version number (terminal)", term.GetValueOrDefault("9F09"));
			Add("84", "Dedicated file name (AID)", r.Aid);
			Add("9F03", "Amount, other", term.GetValueOrDefault("9F03"));
			Add("5F34", "PAN sequence number", img?.Psn);
			Add("9F6E", "Form factor indicator / third party data", img?.First("9F6E"));
			return l;
		}

		// ── helpers ───────────────────────────────────────────────────────
		private static void AddTimes(IsoMessage m, TerminalOutcome o)
		{
			m.Add(7, o.When.ToUniversalTime().ToString("MMddHHmmss"), "MMDDhhmmss");
			m.Add(11, o.Stan);
			m.Add(12, o.When.ToString("HHmmss"), "hhmmss");
			m.Add(13, o.When.ToString("MMdd"), "MMDD");
		}

		public static string ProcessingCode(TxnType t) => TerminalEngine.TypeCode(t) + "0000";
		private static string ProcessingText(TxnType t) => $"{TerminalEngine.TypeCode(t)} {TerminalEngine.TypeName(t).ToLowerInvariant()}, from account 00 (default), to account 00";
		private static string Currency3(string c) => c.Length == 4 ? c.Substring(1) : c;
		private static string CountryAlpha(string country) { try { return IsoCodesDictionary.FindByNumeric(Currency3(country))?.Alpha3 ?? ""; } catch { return ""; } }

		private static string Len(string hex) => HexUtil.BerLength(hex.Length / 2);
		public static string Tlv(IEnumerable<(string Tag, string Name, string Value)> items)
		{
			var sb = new StringBuilder();
			foreach (var (tag, _, v) in items) sb.Append(tag).Append(Len(v)).Append(v);
			return sb.ToString();
		}

		// The messages as text lines (steps panel, report, log).
		public static IEnumerable<string> Lines(IsoMessage m)
		{
			yield return $"{m.Direction}   MTI {m.Mti}   {m.Title}";
			if (m.Note.Length > 0) yield return "  " + m.Note;
			if (m.Fields.Count == 0) yield break;
			yield return $"  Bitmap      {m.PrimaryBitmap}{(m.HasSecondary ? "  secondary " + m.SecondaryBitmap : "")}";
			yield return $"  Bits set    {string.Join(", ", m.Bits)}";
			foreach (var f in m.Fields.OrderBy(f => f.De))
			{
				yield return $"  DE {f.De:D3}  {f.Name,-34} {f.Format,-15} {f.Value}{(f.Note.Length > 0 ? "   (" + f.Note + ")" : "")}";
				foreach (var (tag, name, v) in f.Tlv)
					yield return $"            {tag,-5} {name,-42} {v}";
			}
		}
	}
}
