using System.Text.Json;
using System.Text.Json.Serialization;

namespace TLV_Parser
{
	// ── The issuer behind the test host ──────────────────────────────────────
	// Card ranges, card records with their account, the host log. Synthetic
	// test cards and test keys only. The keys themselves stay in the key
	// profiles (Settings > Issuer Keys); this is what the issuer knows about
	// each card: status, PIN data, the last ATC seen, balance and limits.
	public enum CardStatus { Active, Blocked, Lost, Stolen, Closed }
	public enum PinMethod { None, VisaPvv, Ibm3624 }

	public sealed class IssuerBin
	{
		[JsonPropertyName("bin")] public string Bin { get; set; } = "";
		[JsonPropertyName("name")] public string Name { get; set; } = "";
		[JsonPropertyName("pinMethod")] public PinMethod PinMethod { get; set; } = PinMethod.VisaPvv;
		[JsonPropertyName("pinLength")] public int PinLength { get; set; } = 4;
		[JsonPropertyName("decTable")] public string DecTable { get; set; } = "0123456789012345";
		[JsonPropertyName("maxPinTries")] public int MaxPinTries { get; set; } = 3;
		[JsonPropertyName("blockedMcc")] public List<string> BlockedMcc { get; set; } = new();
		[JsonPropertyName("blockedCountries")] public List<string> BlockedCountries { get; set; } = new();
		[JsonPropertyName("allowContactless")] public bool AllowContactless { get; set; } = true;
		[JsonPropertyName("allowCash")] public bool AllowCash { get; set; } = true;
		[JsonPropertyName("approveUnknownCards")] public bool ApproveUnknownCards { get; set; }
		public override string ToString() => Name.Length > 0 ? $"{Bin}  {Name}" : Bin;
	}

	public sealed class IssuerCard
	{
		[JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N");
		[JsonPropertyName("pan")] public string Pan { get; set; } = "";
		[JsonPropertyName("psn")] public string Psn { get; set; } = "";              // empty: any
		[JsonPropertyName("expiry")] public string Expiry { get; set; } = "";        // YYMM; empty: from the card
		[JsonPropertyName("status")] public CardStatus Status { get; set; } = CardStatus.Active;
		[JsonPropertyName("pvki")] public string Pvki { get; set; } = "1";
		[JsonPropertyName("pvv")] public string Pvv { get; set; } = "";              // empty: from track 2
		[JsonPropertyName("pinOffset")] public string PinOffset { get; set; } = "";
		[JsonPropertyName("pinTries")] public int PinTries { get; set; }
		[JsonPropertyName("lastAtc")] public int LastAtc { get; set; } = -1;
		[JsonPropertyName("currency")] public string Currency { get; set; } = "0784";
		[JsonPropertyName("balance")] public long Balance { get; set; } = 100000;    // minor units
		[JsonPropertyName("held")] public long Held { get; set; }
		[JsonPropertyName("dailyPurchaseLimit")] public long DailyPurchaseLimit { get; set; } = 500000;   // 0 = none
		[JsonPropertyName("dailyCashLimit")] public long DailyCashLimit { get; set; } = 200000;
		[JsonPropertyName("pendingScript")] public ScriptChoice PendingScript { get; set; } = ScriptChoice.None;
		public long Available => Balance - Held;
		public override string ToString() => Sensitive.Pan(Pan) + (Psn.Length > 0 ? "  PSN " + Psn : "");
	}

	public sealed class HostLogEntry
	{
		[JsonPropertyName("when")] public DateTime When { get; set; }
		[JsonPropertyName("cardId")] public string CardId { get; set; } = "";
		[JsonPropertyName("pan")] public string MaskedPan { get; set; } = "";
		[JsonPropertyName("mti")] public string Mti { get; set; } = "";
		[JsonPropertyName("type")] public TxnType Type { get; set; }
		[JsonPropertyName("amount")] public long Amount { get; set; }
		[JsonPropertyName("cash")] public long Cash { get; set; }                     // the cash part (cash, quasi-cash, cashback)
		[JsonPropertyName("currency")] public string Currency { get; set; } = "";
		[JsonPropertyName("rc")] public string Rc { get; set; } = "";
		[JsonPropertyName("auth")] public string AuthCode { get; set; } = "";
		[JsonPropertyName("stan")] public string Stan { get; set; } = "";
		[JsonPropertyName("rrn")] public string Rrn { get; set; } = "";
		[JsonPropertyName("posted")] public long Posted { get; set; }                 // change to the balance
		[JsonPropertyName("hold")] public long Hold { get; set; }                     // change to the held amount
		[JsonPropertyName("balanceAfter")] public long BalanceAfter { get; set; }
		[JsonPropertyName("reversed")] public bool Reversed { get; set; }
		[JsonPropertyName("reason")] public string Reason { get; set; } = "";
	}

	public sealed class IssuerConfig
	{
		[JsonPropertyName("declineUncheckedPin")] public bool DeclineUncheckedPin { get; set; } = true;
		[JsonPropertyName("terminalPinKey")] public string TerminalPinKey { get; set; } = "0123456789ABCDEFFEDCBA9876543210";   // test TPK for the DE 52 PIN block
		[JsonPropertyName("bins")] public List<IssuerBin> Bins { get; set; } = new();
		[JsonPropertyName("cards")] public List<IssuerCard> Cards { get; set; } = new();
		[JsonPropertyName("log")] public List<HostLogEntry> Log { get; set; } = new();
	}

	// %LOCALAPPDATA%\TLV_Parser\issuer.json; PANs and PIN data encrypted with DPAPI.
	public sealed class IssuerStore
	{
		public static string DefaultPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TLV_Parser", "issuer.json");
		private static IssuerStore? _current;
		public static IssuerStore Current => _current ??= Load(DefaultPath);
		public static event Action? Changed;

		public string FilePath { get; }
		public IssuerConfig Config { get; private set; } = new();
		private IssuerStore(string path) { FilePath = path; }

		public static IssuerStore Load(string path)
		{
			var s = new IssuerStore(path);
			try
			{
				if (File.Exists(path))
				{
					s.Config = JsonSerializer.Deserialize<IssuerConfig>(File.ReadAllText(path)) ?? new();
					foreach (var c in s.Config.Cards)
					{
						c.Pan = KeyProfileStore.Unprotect(c.Pan); c.Pvv = KeyProfileStore.Unprotect(c.Pvv); c.PinOffset = KeyProfileStore.Unprotect(c.PinOffset);
					}
					s.Config.TerminalPinKey = KeyProfileStore.Unprotect(s.Config.TerminalPinKey);
				}
			}
			catch { /* unreadable: start empty, not overwritten until saved */ }
			return s;
		}

		public void Save()
		{
			Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
			var json = JsonSerializer.Serialize(Config, new JsonSerializerOptions { WriteIndented = true });
			var copy = JsonSerializer.Deserialize<IssuerConfig>(json)!;
			foreach (var c in copy.Cards)
			{
				c.Pan = KeyProfileStore.Protect(c.Pan); c.Pvv = KeyProfileStore.Protect(c.Pvv); c.PinOffset = KeyProfileStore.Protect(c.PinOffset);
			}
			copy.TerminalPinKey = KeyProfileStore.Protect(copy.TerminalPinKey);
			File.WriteAllText(FilePath, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
			if (ReferenceEquals(this, _current)) Changed?.Invoke();
		}

		public IssuerBin? BinFor(string? pan) => pan == null ? null
			: Config.Bins.Where(b => b.Bin.Length > 0 && pan.StartsWith(b.Bin, StringComparison.Ordinal)).OrderByDescending(b => b.Bin.Length).FirstOrDefault();

		public IssuerCard? CardFor(string? pan, string? psn = null) => pan == null ? null
			: Config.Cards.FirstOrDefault(c => c.Pan == pan && (c.Psn.Length == 0 || psn == null || c.Psn == psn))
			  ?? Config.Cards.FirstOrDefault(c => c.Pan == pan);
	}

	// What the issuer decided and every check it made, in order.
	public sealed class IssuerDecision
	{
		public string Rc = "00", Reason = "";
		public IssuerBin? Bin;
		public IssuerCard? Card;
		public string PinResult = "";      // VERIFIED (method), INCORRECT, NOT CHECKED (why), TRIES EXCEEDED
		public readonly List<(bool Ok, string Check, string Detail)> Checks = new();
		public bool Approved => Rc is "00" or "10" or "11";
		public void Ok(string check, string detail) => Checks.Add((true, check, detail));
		public IssuerDecision Fail(string rc, string check, string detail) { Rc = rc; Reason = $"{check}: {detail}"; Checks.Add((false, check, detail)); return this; }
	}

	public static class IssuerHost
	{
		public static bool Debits(TxnType t) => t is TxnType.Purchase or TxnType.Cash or TxnType.Cashback or TxnType.QuasiCash;
		public static bool IsCash(TxnType t) => t is TxnType.Cash or TxnType.QuasiCash;

		// The authorisation, the way an issuer host checks an online request.
		// Null when the card's BIN has no issuer set-up (the host then only
		// checks the cryptogram, as before).
		public static IssuerDecision? Authorise(IssuerStore store, TerminalOutcome o, LiveTransactionResult t, string? pin, KeyProfile? keys)
		{
			var img = t.Read.Image;
			string? pan = img?.PanDigits;
			var bin = store.BinFor(pan);
			if (bin == null) return null;
			var d = new IssuerDecision { Bin = bin };
			var req = o.Request;
			d.Ok("Card range", $"BIN {bin.Bin}{(bin.Name.Length > 0 ? " (" + bin.Name + ")" : "")} is set up on this issuer");

			// Card on file
			var card = store.CardFor(pan, img?.Psn);
			d.Card = card;
			if (card == null)
			{
				if (!bin.ApproveUnknownCards) return d.Fail("14", "Card on file", $"{Sensitive.Pan(pan!)} is not in the issuer's card records");
				d.Ok("Card on file", "not on file; the card range approves unknown cards (no status, PIN, balance or limit checks)");
			}
			else
			{
				d.Ok("Card on file", $"{Sensitive.Pan(card.Pan)}{(card.Psn.Length > 0 ? ", PSN " + card.Psn : "")}");
				if (card.Psn.Length > 0 && img?.Psn is { } psn && psn != card.Psn) return d.Fail("14", "PAN sequence number", $"card {psn}, on file {card.Psn}");
				switch (card.Status)
				{
					case CardStatus.Lost: return d.Fail("41", "Card status", "LOST card: pick up");
					case CardStatus.Stolen: return d.Fail("43", "Card status", "STOLEN card: pick up");
					case CardStatus.Blocked: return d.Fail("62", "Card status", "BLOCKED: restricted card");
					case CardStatus.Closed: return d.Fail("62", "Card status", "CLOSED account");
				}
				d.Ok("Card status", "ACTIVE");
				string exp = card.Expiry.Length == 4 ? card.Expiry : img?.First("5F24") is { Length: >= 4 } e ? e.Substring(0, 4) : "";
				if (exp.Length == 4 && int.TryParse(exp.Substring(0, 2), out int yy) && int.TryParse(exp.Substring(2), out int mm) && mm is >= 1 and <= 12)
				{
					var end = new DateTime(2000 + yy, mm, DateTime.DaysInMonth(2000 + yy, mm), 23, 59, 59);
					if (o.When > end) return d.Fail("54", "Expiry", $"expired {mm:00}/{yy:00}");
					d.Ok("Expiry", $"valid until {mm:00}/{yy:00}");
				}
			}

			// Cryptogram: an online request must carry a genuine ARQC.
			string cid = t.Cid1.Length > 0 ? t.Cid1.Substring(0, 1) : "";
			if (cid == "8")
			{
				if (!t.ArqcVerified) return d.Fail("05", "Cryptogram", "the ARQC does not verify with the issuer keys");
				d.Ok("Cryptogram", $"ARQC {t.Arqc} verified ({t.Method})");
			}

			// ATC: higher than the last one this issuer saw, or it is a replay.
			if (card != null && t.Atc.Length == 4 && HexUtil.IsHex(t.Atc))
			{
				int atc = Convert.ToInt32(t.Atc, 16);
				int last = card.LastAtc;
				card.LastAtc = Math.Max(card.LastAtc, atc);
				if (last >= 0 && atc <= last) return d.Fail("05", "ATC", $"ATC {atc:X4} is not higher than the last seen {last:X4} (replayed or cloned cryptogram)");
				d.Ok("ATC", last >= 0 ? $"{atc:X4} after the last seen {last:X4}" : $"{atc:X4} (first seen)");
			}

			// Online PIN
			if (!string.IsNullOrEmpty(pin) && card != null)
			{
				var r = CheckPin(store, bin, card, pan!, t.Read.Image?.First("57"), pin, keys, d);
				if (r != null) return r;
			}
			else if (!string.IsNullOrEmpty(pin))
			{
				d.PinResult = "NOT CHECKED (card not on file)";
				if (store.Config.DeclineUncheckedPin) return d.Fail("55", "Online PIN", "the card is not on file, so its PIN cannot be checked");
			}

			// Rules
			bool contactless = o.Entry.StartsWith("CONTACTLESS");
			if (contactless && !bin.AllowContactless) return d.Fail("57", "Card range rules", "contactless not allowed");
			if ((IsCash(req.Type) || req.Type == TxnType.Cashback) && !bin.AllowCash) return d.Fail("57", "Card range rules", "cash not allowed");
			string mcc = Iso8583.Mcc(req.Type);
			if (bin.BlockedMcc.Contains(mcc)) return d.Fail("57", "Card range rules", $"merchant category {mcc} blocked");
			string country = req.Country.Length == 4 ? req.Country.Substring(1) : req.Country;
			if (bin.BlockedCountries.Any(c => c.TrimStart('0') == country.TrimStart('0'))) return d.Fail("62", "Card range rules", $"terminal country {req.Country} blocked");
			d.Ok("Card range rules", $"{(contactless ? "contactless" : "chip")}, MCC {mcc}, country {req.Country} allowed");

			// Funds and limits
			if (card != null)
			{
				long amount = TerminalEngine.NeedsAmount(req.Type) ? o.Total : 0;
				if (req.Type is TxnType.Balance) d.Ok("Balance", $"available {Money(card.Available, card)}");
				else if (Debits(req.Type) || req.Type == TxnType.PreAuth)
				{
					if (amount > card.Available) return d.Fail("51", "Funds", $"{Money(amount, card)} requested, {Money(card.Available, card)} available");
					d.Ok("Funds", $"{Money(amount, card)} of {Money(card.Available, card)} available");
					long cash = IsCash(req.Type) ? amount : req.Type == TxnType.Cashback ? req.CashbackMinor : 0;
					var today = store.Config.Log.Where(l => l.CardId == card.Id && !l.Reversed && l.When.Date == o.When.Date && l.Rc == "00").ToList();
					long spent = today.Sum(l => l.Amount), cashSpent = today.Sum(l => l.Cash);
					if (card.DailyPurchaseLimit > 0 && spent + amount > card.DailyPurchaseLimit)
						return d.Fail("61", "Daily limit", $"{Money(spent, card)} spent today + {Money(amount, card)} exceeds the limit {Money(card.DailyPurchaseLimit, card)}");
					if (cash > 0 && card.DailyCashLimit > 0 && cashSpent + cash > card.DailyCashLimit)
						return d.Fail("61", "Daily cash limit", $"{Money(cashSpent, card)} cash today + {Money(cash, card)} exceeds the limit {Money(card.DailyCashLimit, card)}");
					d.Ok("Daily limits", $"today {Money(spent + amount, card)} of {(card.DailyPurchaseLimit > 0 ? Money(card.DailyPurchaseLimit, card) : "no limit")}");
				}
			}
			d.Reason = req.Type == TxnType.Balance && card != null ? $"Available balance {Money(card.Available, card)}" : "Approved by the issuer";
			return d;
		}

		private static IssuerDecision? CheckPin(IssuerStore store, IssuerBin bin, IssuerCard card, string pan, string? track2, string pin, KeyProfile? keys, IssuerDecision d)
		{
			if (bin.MaxPinTries > 0 && card.PinTries >= bin.MaxPinTries)
			{ d.PinResult = "TRIES EXCEEDED"; return d.Fail("75", "Online PIN", $"PIN tries exceeded ({card.PinTries} of {bin.MaxPinTries}); reset the tries in Issuer Setup"); }
			var (result, detail) = VerifyPin(bin, card, pan, track2, pin, keys?.Pvk ?? "");
			if (result == null)
			{
				d.PinResult = "NOT CHECKED (" + detail + ")";
				if (store.Config.DeclineUncheckedPin) return d.Fail("55", "Online PIN", "cannot be checked: " + detail);
				d.Ok("Online PIN", "not checked: " + detail);
				return null;
			}
			if (result == false)
			{
				card.PinTries++;
				d.PinResult = "INCORRECT";
				if (bin.MaxPinTries > 0 && card.PinTries >= bin.MaxPinTries) { d.PinResult = "TRIES EXCEEDED"; return d.Fail("75", "Online PIN", $"incorrect; PIN tries now exceeded ({card.PinTries} of {bin.MaxPinTries}): {detail}"); }
				return d.Fail("55", "Online PIN", $"incorrect ({card.PinTries} of {bin.MaxPinTries} tries): {detail}");
			}
			card.PinTries = 0;
			d.PinResult = "VERIFIED (" + (bin.PinMethod == PinMethod.VisaPvv ? "PVV" : "IBM 3624") + ")";
			d.Ok("Online PIN", "verified: " + detail);
			return null;
		}

		// True / false when checked, null when it cannot be checked (with why).
		public static (bool? Ok, string Detail) VerifyPin(IssuerBin bin, IssuerCard card, string pan, string? track2, string pin, string pvk)
		{
			if (bin.PinMethod == PinMethod.None) return (null, "no PIN method for this card range");
			if (pvk.Length != 32 || !HexUtil.IsHex(pvk)) return (null, "no PVK in the card's key profile (Settings > Issuer Keys)");
			if (pin.Length < 4 || !pin.All(char.IsDigit)) return (false, "PIN is not 4 to 12 digits");
			try
			{
				if (bin.PinMethod == PinMethod.VisaPvv)
				{
					string pvki = card.Pvki, pvv = card.Pvv;
					if (pvv.Length != 4 && track2 != null)
					{
						string t2 = track2.ToUpperInvariant().TrimEnd('F');
						int sep = t2.IndexOf('D');
						if (sep > 0 && t2.Length >= sep + 8 + 5) { string dd = t2.Substring(sep + 8); pvki = dd.Substring(0, 1); pvv = dd.Substring(1, 4); }
					}
					if (pvv.Length != 4 || pvki.Length != 1) return (null, "no PVV on file or in track 2");
					string calc = EmvCrypto.Pvv(pan, pvki[0], pin, pvk);
					return (calc == pvv, $"Visa PVV, PVKI {pvki}, PVV computed from the PIN {(calc == pvv ? "matches" : "does not match")} the PVV on {(card.Pvv.Length == 4 ? "file" : "track 2")}");
				}
				if (card.PinOffset.Length == 0) return (null, "no PIN offset on file");
				string natural = Ibm3624Natural(pan, pvk, bin.DecTable, pin.Length);
				string expected = AddDigits(natural, card.PinOffset.PadRight(pin.Length, '0').Substring(0, pin.Length));
				return (expected == pin, $"IBM 3624, natural PIN + offset {(expected == pin ? "matches" : "does not match")} the PIN entered");
			}
			catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or ArgumentException) { return (null, "the PVK cannot be used: " + ex.Message); }
		}

		// IBM 3624: 3DES(PVK)[validation data] decimalised, leftmost PIN-length digits.
		// Validation data: the 12 rightmost PAN digits without the check digit, padded with F.
		public static string Ibm3624Natural(string pan, string pvk, string decTable, int length)
		{
			string body = pan.Substring(0, pan.Length - 1);
			string vd = body.Substring(Math.Max(0, body.Length - 12)).PadLeft(12, '0') + "FFFF";
			string enc = HexUtil.Hex(EmvCrypto.TripleDes(HexUtil.Bytes(pvk), HexUtil.Bytes(vd)));
			string table = decTable.Length == 16 && decTable.All(char.IsDigit) ? decTable : "0123456789012345";
			return new string(enc.Take(length).Select(c => table[Convert.ToInt32(c.ToString(), 16)]).ToArray());
		}

		private static string AddDigits(string a, string b) => new string(a.Zip(b, (x, y) => (char)('0' + (x - '0' + y - '0') % 10)).ToArray());
		private static string SubDigits(string a, string b) => new string(a.Zip(b, (x, y) => (char)('0' + (x - y + 10) % 10)).ToArray());

		// Sets the card's PIN data from a test PIN (the PIN itself is not stored).
		public static string SetPin(IssuerBin bin, IssuerCard card, string pin, string pvk)
		{
			if (pin.Length is < 4 or > 12 || !pin.All(char.IsDigit)) return "The PIN is 4 to 12 digits.";
			if (pvk.Length != 32 || !HexUtil.IsHex(pvk)) return "The card's key profile has no PVK (Settings > Issuer Keys).";
			if (bin.PinMethod == PinMethod.VisaPvv) { card.Pvv = EmvCrypto.Pvv(card.Pan, card.Pvki.Length == 1 ? card.Pvki[0] : '1', pin, pvk); card.PinTries = 0; return ""; }
			if (bin.PinMethod == PinMethod.Ibm3624) { card.PinOffset = SubDigits(pin, Ibm3624Natural(card.Pan, pvk, bin.DecTable, pin.Length)); card.PinTries = 0; return ""; }
			return "The card range has no PIN method.";
		}

		// ── ISO 9564 format 0 PIN block, as the terminal builds it for DE 52 ──
		public static string PinBlock0(string pin, string pan)
		{
			string p = ("0" + pin.Length.ToString("X") + pin).PadRight(16, 'F');
			string body = pan.Substring(0, pan.Length - 1);
			string a = "0000" + body.Substring(Math.Max(0, body.Length - 12)).PadLeft(12, '0');
			return HexUtil.Hex(EmvCrypto.Xor(HexUtil.Bytes(p), HexUtil.Bytes(a)));
		}

		public static string PinFromBlock0(string block, string pan)
		{
			string body = pan.Substring(0, pan.Length - 1);
			string a = "0000" + body.Substring(Math.Max(0, body.Length - 12)).PadLeft(12, '0');
			string p = HexUtil.Hex(EmvCrypto.Xor(HexUtil.Bytes(block), HexUtil.Bytes(a)));
			int n = Convert.ToInt32(p.Substring(1, 1), 16);
			return p.Substring(2, n);
		}

		// Puts the card of a transaction on file (and its BIN as a card range when
		// it has none), with the PAN, PSN and expiry read from the card.
		public static string AddCard(IssuerStore store, TerminalOutcome o) => string.Join(" ", SetUpFromCard(store, null, o, "", "", null));

		// Everything the issuer needs for the card of a transaction, in one go:
		// the card range (named after the application, Visa PVV when track 2
		// carries a PVKI + PVV), the card record (PAN, PSN, expiry, currency,
		// PVKI from the card), a key profile for the BIN (the IMK typed on the
		// terminal and the PVK given here) and, with a test PIN, the PVV or
		// offset on file. Test cards and test keys only; nothing is logged.
		public static List<string> SetUpFromCard(IssuerStore store, KeyProfileStore? keys, TerminalOutcome o, string pvk, string testPin, long? balance)
		{
			var done = new List<string>();
			var read = o.Txn?.Read;
			var img = read?.Image;
			string? pan = img?.PanDigits;
			if (string.IsNullOrEmpty(pan) || pan.Length < 12) { done.Add("The transaction has no PAN read from the card."); return done; }
			string bin6 = pan.Substring(0, 6), label = read!.Label.Length > 0 ? read.Label : EmvTlvParser.BinScheme(pan);
			pvk = KeyFieldCheck.Clean(pvk);
			if (pvk.Length > 0 && KeyFieldCheck.Problem(pvk) is { Length: > 0 } bad) { done.Add("PVK: " + bad); return done; }
			if (pvk.Length is not (0 or 32)) { done.Add("The PVK is a double-length key (32 hex characters)."); return done; }

			// Track 2: PVKI (1 digit) + PVV (4 digits) open the discretionary data.
			string pvki = "", t2Pvv = "";
			if (img!.First("57") is { } t2raw)
			{
				string t2 = t2raw.ToUpperInvariant().TrimEnd('F'); int sep = t2.IndexOf('D');
				if (sep > 0 && t2.Length >= sep + 8 + 5 && t2.Substring(sep + 8, 5).All(char.IsDigit)) { pvki = t2.Substring(sep + 8, 1); t2Pvv = t2.Substring(sep + 9, 4); }
			}

			var bin = store.BinFor(pan);
			if (bin == null)
			{
				bin = new IssuerBin { Bin = bin6, Name = label, PinMethod = PinMethod.VisaPvv, MaxPinTries = 3 };
				store.Config.Bins.Add(bin);
				done.Add($"Card range {bin6} ({label}) added: online PIN by Visa PVV, 3 PIN tries, contactless and cash allowed.");
			}
			else done.Add($"Card range {bin.Bin} already set up.");

			string psn = img.Psn ?? "";
			var card = store.CardFor(pan, psn);
			if (card == null)
			{
				card = new IssuerCard { Pan = pan, Psn = psn, Currency = o.Request.Currency.Length == 4 ? o.Request.Currency : "0784" };
				store.Config.Cards.Add(card);
				done.Add($"Card {Sensitive.Pan(pan)}{(psn.Length > 0 ? " PSN " + psn : "")} put on file: ACTIVE, balance {TerminalEngine.Money(balance ?? card.Balance, card.Currency)}, daily limits {TerminalEngine.Money(card.DailyPurchaseLimit, card.Currency)} purchase / {TerminalEngine.Money(card.DailyCashLimit, card.Currency)} cash.");
			}
			else done.Add($"Card {Sensitive.Pan(pan)} already on file: updated.");
			card.Expiry = img.First("5F24") is { Length: >= 4 } e ? e.Substring(0, 4) : card.Expiry;
			if (pvki.Length == 1) card.Pvki = pvki;
			if (balance is { } b) card.Balance = b;
			card.Status = CardStatus.Active; card.PinTries = 0; card.LastAtc = -1;

			// Key profile for the BIN
			if (keys != null)
			{
				var profile = keys.ForPan(pan);
				string imk = o.Request.TestImkAc.Length is 32 or 48 && HexUtil.IsHex(o.Request.TestImkAc) ? o.Request.TestImkAc.ToUpperInvariant() : "";
				if (profile == null)
				{
					profile = new KeyProfile { Name = $"{label} {bin6}", Scheme = EmvTlvParser.BinScheme(pan) is var sch && sch.Length > 0 && !label.Contains("Jaywan", StringComparison.OrdinalIgnoreCase) ? sch : label.Split(' ')[0], Bins = { bin6 } };
					keys.Profiles.Add(profile);
					done.Add($"Key profile \"{profile.Name}\" created for BIN {bin6}.");
				}
				if (profile.ImkAc.Length == 0 && imk.Length > 0) { profile.ImkAc = imk; done.Add($"IMK-AC from the terminal stored in the key profile (KCV {EmvCrypto.Kcv(imk)})."); }
				if (pvk.Length == 32) { profile.Pvk = pvk; done.Add($"PVK stored in the key profile (KCV {EmvCrypto.Kcv(pvk)})."); }
				else if (profile.Pvk.Length != 32 && testPin.Length > 0)
				{
					// No PVK at hand: a random test PVK lets the issuer keep a PVV for
					// the test PIN (the PVV in track 2 then no longer applies).
					profile.Pvk = HexUtil.Hex(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
					done.Add($"No PVK given: a random test PVK was generated and stored in the key profile (KCV {EmvCrypto.Kcv(profile.Pvk)}).");
				}
				keys.Save();
				pvk = profile.Pvk;
			}

			// PIN data
			if (testPin.Length > 0)
			{
				string problem = SetPin(bin, card, testPin, pvk);
				done.Add(problem.Length > 0 ? "Test PIN not set: " + problem : $"Test PIN set: PVV computed with the PVK (PVKI {card.Pvki}) and kept on file; the PIN itself is not stored.");
			}
			else if (t2Pvv.Length == 4)
			{
				card.Pvv = "";
				done.Add(pvk.Length == 32
					? $"Online PIN checked against the PVV in track 2 (PVKI {pvki}) with the PVK: this works when the PVK is the one the card was personalised with."
					: $"Track 2 carries PVKI {pvki} + a PVV, but there is no PVK: add the card's PVK (or a test PVK plus a test PIN) or every online PIN is declined with 55.");
			}
			store.Save();
			return done;
		}

		// ── Posting: what the approved transaction does to the account ──────
		public static void Post(IssuerStore store, TerminalOutcome o)
		{
			var card = o.Issuer?.Card ?? store.Config.Cards.FirstOrDefault(c => c.Id == o.IssuerCardId);
			if (card == null && o.Issuer == null) return;
			var req = o.Request;
			long amount = TerminalEngine.NeedsAmount(req.Type) ? o.Total : 0;
			var e = Entry(o, card);
			if (card != null && o.Approved)
			{
				if (Debits(req.Type)) { card.Balance -= amount; e.Posted = -amount; e.Cash = IsCash(req.Type) ? amount : req.Type == TxnType.Cashback ? req.CashbackMinor : 0; }
				else if (req.Type == TxnType.PreAuth) { card.Held += amount; e.Hold = amount; }
				else if (req.Type is TxnType.Refund or TxnType.Deposit) { card.Balance += amount; e.Posted = amount; }
				e.Amount = Debits(req.Type) || req.Type == TxnType.PreAuth ? amount : 0;
				e.BalanceAfter = card.Balance;
			}
			store.Config.Log.Add(e);
			try { store.Save(); } catch { }
		}

		// A void reverses the original's posting; a completion turns the hold into a debit.
		public static void Void(IssuerStore store, TerminalOutcome original, TerminalOutcome v)
		{
			var orig = store.Config.Log.LastOrDefault(l => l.Rrn == original.Rrn && l.Rc == "00" && !l.Reversed && l.Mti != "0400");
			var card = orig == null ? null : store.Config.Cards.FirstOrDefault(c => c.Id == orig.CardId);
			var e = Entry(v, card);
			if (v.Approved && orig != null && card != null)
			{
				card.Balance -= orig.Posted; card.Held -= orig.Hold; orig.Reversed = true;
				e.Posted = -orig.Posted; e.Hold = -orig.Hold; e.BalanceAfter = card.Balance;
			}
			store.Config.Log.Add(e);
			try { store.Save(); } catch { }
		}

		public static void Complete(IssuerStore store, TerminalOutcome pre, TerminalOutcome c)
		{
			var orig = store.Config.Log.LastOrDefault(l => l.Rrn == pre.Rrn && l.Rc == "00" && !l.Reversed);
			var card = orig == null ? null : store.Config.Cards.FirstOrDefault(x => x.Id == orig.CardId);
			var e = Entry(c, card);
			if (c.Approved && orig != null && card != null)
			{
				card.Held -= orig.Hold; card.Balance -= c.Request.AmountMinor; orig.Reversed = true;
				e.Hold = -orig.Hold; e.Posted = -c.Request.AmountMinor; e.Amount = c.Request.AmountMinor; e.BalanceAfter = card.Balance;
			}
			store.Config.Log.Add(e);
			try { store.Save(); } catch { }
		}

		private static HostLogEntry Entry(TerminalOutcome o, IssuerCard? card) => new()
		{
			When = o.When, CardId = card?.Id ?? "", MaskedPan = card != null ? Sensitive.Pan(card.Pan) : o.MaskedPan,
			Mti = string.Join(" / ", o.Messages.Select(m => m.Mti).Where(m => m != "—")), Type = o.Request.Type,
			Currency = o.Request.Currency, Rc = o.ResponseCode, AuthCode = o.AuthCode, Stan = o.Stan, Rrn = o.Rrn,
			BalanceAfter = card?.Balance ?? 0, Reason = o.Reason
		};

		private static string Money(long minor, IssuerCard c) => TerminalEngine.Money(minor, c.Currency);
	}
}
