using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace TLV_Parser
{
	// ── The terminal: one transaction, the way a POS runs it ─────────────────
	public enum TxnType { Purchase, Cash, Cashback, Refund, Balance, PreAuth, Completion, Void, QuasiCash, Deposit, PinUnblock, AppUnblock }

	public sealed class TerminalRequest
	{
		public TxnType Type = TxnType.Purchase;
		public long AmountMinor, CashbackMinor;            // in minor units (fils, cents)
		public string Country = "0784", Currency = "0784";
		public ReadInterface Interface = ReadInterface.Auto;
		public string TerminalId = "TEST0001";
		public TerminalOutcome? Original;                  // the transaction a void or completion refers to
		public string TestImkAc = "";
		public long ContactlessCvmLimitMinor = 50000;      // reader CVM required limit (AED 500.00 by default)                      // used when no key profile matches the BIN (test keys only)
	}

	// What the card says about its form factor: a plastic card, or a phone /
	// watch wallet (Apple Pay, Google Pay, Samsung Pay and others look alike
	// to a terminal: a contactless EMV card with a token PAN).
	public sealed record WalletInfo(bool IsDevice, string Device, bool DeviceCvm, string Evidence);

	public sealed class TerminalOutcome
	{
		public bool Approved, Voided, Completed;
		public string HostPin = "";   // online PIN at the host: VERIFIED, INCORRECT, NOT VERIFIED (…), BYPASSED
		public bool TapAgain;          // contactless communication broke off (card moved): present it again
		public string Result = "", Reason = "", ResponseCode = "", AuthCode = "", Entry = "", Cvm = "", MaskedPan = "", Label = "", KeyProfile = "";
		public DateTime When = DateTime.Now;
		public TerminalRequest Request = new();
		public LiveTransactionResult? Txn;
		public ReadOptions Options = new();
		public LiveTransactionOptions Keys = new();
		public WalletInfo? Wallet;
		public string Receipt = "";
		public string Stan = "", Rrn = "", HostNote = "";              // ISO 8583 trace numbers; why no host message was sent
		public List<IsoMessage> Messages = new();                      // the host messages (ISO 8583), request and response
		public IssuerDecision? Issuer;                                 // the issuer's checks and decision (null: no issuer set-up for the BIN)
		public string IssuerCardId = "";
		internal string PinBlock = "";                                 // DE 52, encrypted under the test TPK; never shown
		public long Total => Request.AmountMinor + (Request.Type == TxnType.Cashback ? Request.CashbackMinor : 0);
	}

	// The terminal's logic, apart from the screen: build the terminal data for
	// the transaction type, run the EMV transaction (keys picked by BIN from the
	// issuer key profiles once the card is read, like a host would), let a
	// simulated host authorise when the ARQC verifies, and decide the result.
	public static class TerminalEngine
	{
		// 9C, the transaction type (ISO 8583 processing code, first two digits).
		public static string TypeCode(TxnType t) => t switch
		{
			TxnType.Cash => "01", TxnType.Cashback => "09", TxnType.Refund => "20", TxnType.Balance => "31",
			TxnType.QuasiCash => "11", TxnType.Deposit => "21", TxnType.Void => "02", _ => "00"
		};

		public static string TypeName(TxnType t) => t switch
		{
			TxnType.Cash => "CASH ADVANCE", TxnType.Cashback => "PURCHASE + CASHBACK", TxnType.Refund => "REFUND",
			TxnType.Balance => "BALANCE INQUIRY", TxnType.PreAuth => "PRE-AUTHORISATION", TxnType.Completion => "PRE-AUTH COMPLETION",
			TxnType.Void => "VOID", TxnType.QuasiCash => "QUASI-CASH", TxnType.Deposit => "CASH DEPOSIT",
			TxnType.PinUnblock => "PIN UNBLOCK", TxnType.AppUnblock => "APPLICATION UNBLOCK", _ => "PURCHASE"
		};

		// Types the card takes part in; a void and a completion are terminal and host only.
		public static bool NeedsCard(TxnType t) => t is not (TxnType.Void or TxnType.Completion);
		public static bool NeedsAmount(TxnType t) => t is not (TxnType.Balance or TxnType.Void or TxnType.PinUnblock or TxnType.AppUnblock);

		public static TerminalOutcome Run(ICardTransport card, TerminalRequest req, KeyProfileStore store, Func<string, string, RsaPublicKey?>? ca,
			Action<string>? onSection = null, Func<bool, string?, string?>? askPin = null, Action<string>? onTrace = null, Func<string?>? askOnlinePin = null,
			IssuerStore? issuer = null)
		{
			var o = new TerminalOutcome { Request = req };
			issuer ??= IssuerStore.Current;
			KeyProfile? profile = null;
			long total = NeedsAmount(req.Type) ? o.Total : 0;
			var iface = InterfacePasses.PassInterface(req.Interface, card.Name, card.Atr);
			o.Entry = iface == ReadInterface.Contactless ? "CONTACTLESS" : "CHIP";
			var opt = new ReadOptions
			{
				Interface = iface, Amount = total.ToString("D12"), Country = req.Country, Currency = req.Currency,
				CaLookup = ca, OnSection = onSection, OnTrace = onTrace, AskPin = askPin
			};
			ApplyTerminalData(opt, CardReaderForm.DefaultTerminalData);
			opt.ContactlessCvmLimit = req.ContactlessCvmLimitMinor.ToString("D12");   // the same terminal profile as the Card Reader screen
			opt.Terminal["9C"] = TypeCode(req.Type);
			opt.Terminal["9F03"] = (req.Type == TxnType.Cashback ? req.CashbackMinor : 0).ToString("D12");
			var keys = new LiveTransactionOptions
			{
				AskPin = askPin != null, Oda = OdaChoice.Auto, HostOfflineWithoutKeys = true,
				// EMV: a refund asks the card for an AAC; every other type lets the terminal decide.
				FirstAc = req.Type == TxnType.Refund ? FirstAcChoice.Aac : FirstAcChoice.TerminalDecision,
				Script = req.Type switch { TxnType.PinUnblock => ScriptChoice.PinUnblock, TxnType.AppUnblock => ScriptChoice.ApplicationUnblock, _ => ScriptChoice.None },
				KeysFor = (pan, k) =>
				{
					var p = store.ForPan(pan);
					profile = p;
					// A script the issuer queued for this card goes out with this transaction.
					if (k.Script == ScriptChoice.None && issuer.BinFor(pan) != null && issuer.CardFor(pan) is { PendingScript: not ScriptChoice.None } queued)
					{ k.Script = queued.PendingScript; o.IssuerCardId = queued.Id; }
					if (p == null || p.ImkAc.Length == 0)
					{
						if (req.TestImkAc.Length is 32 or 48 && HexUtil.IsHex(req.TestImkAc)) { k.ImkAc = k.ImkSmi = k.ImkSmc = req.TestImkAc.ToUpperInvariant(); o.KeyProfile = "IMK typed on the terminal (KCV " + EmvCrypto.Kcv(req.TestImkAc) + ")"; }
						return;
					}
					k.ImkAc = p.ImkAc; k.ImkSmi = p.ImkSmi.Length > 0 ? p.ImkSmi : p.ImkAc; k.ImkSmc = p.ImkSmc.Length > 0 ? p.ImkSmc : p.ImkAc;
					o.KeyProfile = p.Name;
				}
			};
			o.Options = opt; o.Keys = keys;
			if (askOnlinePin != null)
				opt.AskOnlinePin = r =>
				{
					string? pin = askOnlinePin();
					if (string.IsNullOrEmpty(pin)) { o.HostPin = "BYPASSED"; return pin; }
					// The terminal sends the PIN as an ISO 9564 format 0 block under
					// the terminal PIN key (DE 52); the host decrypts it to check it.
					string? cardPan = r.Image?.PanDigits;
					if (cardPan != null)
						try { o.PinBlock = HexUtil.Hex(EmvCrypto.TripleDes(HexUtil.Bytes(issuer.Config.TerminalPinKey), HexUtil.Bytes(IssuerHost.PinBlock0(pin, cardPan)))); } catch { o.PinBlock = ""; }
					if (issuer.BinFor(cardPan) != null) { o.HostPin = "SENT"; return pin; }   // the issuer checks it with the authorisation
					// No issuer set-up for the BIN: the host checks the Visa PVV in
					// track 2 when the key profile has a PVK; a PIN it cannot check
					// is declined (55) unless Issuer Setup allows it.
					o.HostPin = HostPinCheck(r.Image?.First("57"), profile?.Pvk ?? "", pin);
					if (o.HostPin == "INCORRECT") keys.Arc = "55";
					else if (o.HostPin.StartsWith("NOT VERIFIED") && issuer.Config.DeclineUncheckedPin) { o.HostPin = "NOT CHECKED" + o.HostPin.Substring("NOT VERIFIED".Length); keys.Arc = "55"; }
					return pin;
				};

			// The issuer's authorisation: on a verified ARQC before the ARPC
			// (contact), or after the card left (contactless, TC advice, refund).
			IssuerDecision? Authorise(LiveTransactionResult t)
			{
				if (o.Issuer != null) return o.Issuer;
				string? pin = null;
				if (o.PinBlock.Length == 16 && t.Read.Image?.PanDigits is { } p)
					try { pin = IssuerHost.PinFromBlock0(HexUtil.Hex(EmvCrypto.TripleDes(HexUtil.Bytes(issuer.Config.TerminalPinKey), HexUtil.Bytes(o.PinBlock), false)), p); } catch { }
				var d = IssuerHost.Authorise(issuer, o, t, pin, profile);
				if (d != null)
				{
					o.Issuer = d;
					if (d.Card != null) o.IssuerCardId = d.Card.Id;
					if (o.PinBlock.Length > 0) d.Checks.Insert(1, (true, "PIN block (DE 52)", $"ISO 9564 format 0, decrypted under the terminal PIN key (KCV {KeyProfileStore.Kcv(issuer.Config.TerminalPinKey)})"));
					if (d.PinResult.Length > 0) o.HostPin = d.PinResult;
				}
				return d;
			}
			keys.Authorise = t => Authorise(t)?.Rc;

			try
			{
				var t = LiveTransaction.Run(card, opt, keys);
				o.Txn = t;
				if (o.Issuer == null && t.Cid1.Length > 0 && !t.NoIssuerKeys) Authorise(t);
				Decide(o, t);
				if (o.Issuer != null || o.IssuerCardId.Length > 0)
				{
					if (o.Issuer?.Card is { } c && t.ScriptAccepted && c.PendingScript != ScriptChoice.None && c.PendingScript == keys.Script) c.PendingScript = ScriptChoice.None;
				}
			}
			catch (CardReadException ex)
			{
				o.Txn = new LiveTransactionResult { Read = ex.Partial };
				o.Approved = false; o.Result = "DECLINED"; o.ResponseCode = "";
				o.Reason = ex.Message.Contains("IMK-AC") ? "No issuer keys for this card's BIN: add a key profile in Settings > Issuer Keys" : "Card error: " + ex.Message;
				// 6300 / 6F00 from a contactless reader: the reader lost the card
				// mid-command (moved away, or held too briefly), not a card answer.
				if (iface == ReadInterface.Contactless && LostInField(ex.Message)) { o.TapAgain = true; o.Result = "CARD READ ERROR"; o.Reason = $"The contactless reader lost the card ({ex.Message.TrimEnd('.')}): hold the card flat on the reader until the terminal beeps"; }
			}
			catch (PcscException ex)
			{
				o.Approved = false; o.Result = "CARD ERROR"; o.Reason = ex.Message + " (card removed or not responding)";
				o.TapAgain = iface == ReadInterface.Contactless;
			}

			var img = o.Txn?.Read.Image;
			o.MaskedPan = TransactionReport.MaskPan(img?.PanDigits) ?? "";
			o.Label = Ascii(img?.First("9F12")) is { Length: > 0 } n ? n : Ascii(img?.First("50")) is { Length: > 0 } l ? l : o.Txn?.Read.Label ?? "";
			o.Wallet = img == null ? null : Wallet(img);
			if (o.Wallet is { IsDevice: true }) o.Entry = "CONTACTLESS - MOBILE WALLET";
			o.Cvm = o.Wallet is { DeviceCvm: true } ? "DEVICE VERIFIED (CDCVM)"
				: o.HostPin switch
				{
					"VERIFIED" => "ONLINE PIN VERIFIED",
					"INCORRECT" => "ONLINE PIN INCORRECT",
					"TRIES EXCEEDED" => "ONLINE PIN TRIES EXCEEDED",
					{ } h when h.StartsWith("VERIFIED (") => "ONLINE PIN " + h,
					{ } h when h.StartsWith("NOT CHECKED") => "ONLINE PIN " + h,
					"BYPASSED" => "PIN BYPASSED",
					"" => CvmText(o.Txn),
					_ => o.Txn?.NoIssuerKeys == true ? "ONLINE PIN (host unavailable)" : "ONLINE PIN ENTERED"
				};
			o.Messages = Iso8583.Build(o);
			if (o.Issuer != null || o.IssuerCardId.Length > 0) IssuerHost.Post(issuer, o);
			o.Receipt = Receipt(o);
			return o;
		}

		// The result as the terminal reports it: the card's last cryptogram
		// decides, and an online one needs the host's verification of the ARQC.
		public static void Decide(TerminalOutcome o, LiveTransactionResult t)
		{
			var r = t.Read;
			var type = o.Request.Type;
			string cid1 = t.Cid1.Length >= 2 ? t.Cid1.Substring(0, 1) : "", cid2 = t.Cid2.Length >= 2 ? t.Cid2.Substring(0, 1) : "";
			bool contactless = r.GpoAc != null;

			var issuer = o.Issuer;
			if (type == TxnType.Refund && issuer is { Approved: false }) { Set(o, false, "DECLINED", issuer.Rc, "Issuer: " + issuer.Reason); return; }
			if (type == TxnType.Refund)
			{
				// The card's AAC is the expected answer to a refund; the acquirer credits the account.
				if (cid1 is "0" or "4" or "8") Set(o, true, "APPROVED", "00", $"Refund accepted; the card returned {(cid1 == "0" ? "an AAC, as EMV requires for a refund" : cid1 == "4" ? "a TC" : "an ARQC")}");
				else Set(o, false, "DECLINED", "", t.Summary.LastOrDefault() ?? "The card returned no cryptogram");
				return;
			}
			if (cid1 == "0") { Set(o, false, "DECLINED", "Z1", "Declined offline by the card (AAC)"); return; }
			if (t.NoIssuerKeys)
			{
				const string add = "No issuer keys for this BIN, so the host is unavailable: add a key profile (Settings > Issuer Keys) or type a test IMK-AC in Terminal settings";
				if (cid1 == "4") { Set(o, true, "APPROVED", "Y1", "Approved offline by the card (TC)"); return; }
				if (type is TxnType.PinUnblock or TxnType.AppUnblock) { Set(o, false, "DECLINED", "", "Unblock needs the issuer: " + add); return; }
				if (cid2 == "4") { Set(o, true, "APPROVED", "Y3", "Approved offline: host unavailable, the card accepted (TC). " + add); return; }
				Set(o, false, "DECLINED", "Z3", (contactless ? "The card asked to go online (ARQC). " : cid2 == "0" ? "Host unavailable and the card declined (AAC). " : "") + add);
				return;
			}
			if (type is TxnType.PinUnblock or TxnType.AppUnblock)
			{
				if (cid1 != "8") { Set(o, false, "DECLINED", "", "The card did not go online, so the issuer could not send the unblock script"); return; }
				if (!t.ArqcVerified) { Set(o, false, "DECLINED", "05", "Host: the card's ARQC does not verify with the issuer keys; no script sent"); return; }
				if (t.ScriptAccepted) { Set(o, true, "APPROVED", "00", type == TxnType.PinUnblock ? "PIN unblocked: the card accepted the issuer's PIN UNBLOCK script" : "Application unblocked: the card accepted the issuer's APPLICATION UNBLOCK script"); o.AuthCode = AuthCode(t); }
				else Set(o, false, "DECLINED", "00", t.ScriptSent ? "The card rejected the issuer script (check IMK-SMI and the script MAC order)" : "The issuer script was not sent");
				return;
			}
			if (cid1 == "4") { Set(o, true, "APPROVED", "Y1", "Approved offline by the card (TC)"); return; }
			if (cid1 == "8" && t.ArqcVerified && issuer is { Approved: false }) { Set(o, false, "DECLINED", issuer.Rc, $"Issuer: {issuer.Reason}"); return; }
			if (cid1 == "8" && t.ArqcVerified && o.HostPin == "INCORRECT") { Set(o, false, "DECLINED", "55", "Incorrect PIN: the host checked the online PIN against the card's PVV"); return; }
			if (cid1 == "8" && t.ArqcVerified && o.HostPin.StartsWith("NOT CHECKED")) { Set(o, false, "DECLINED", "55", "Online PIN " + o.HostPin + ": the host cannot check this PIN, so it declines (use \"Set up issuer\" above the receipt to add the BIN, card and PVK, or turn off \"Decline an online PIN the host cannot check\" in Settings > Issuer Setup)"); return; }
			if (cid1 != "8") { Set(o, false, "DECLINED", "", t.Summary.LastOrDefault() ?? "The card returned no cryptogram"); return; }
			if (!t.ArqcVerified)
			{
				string why = o.Wallet is { IsDevice: true } || IsWallet(r)
					? "Host: the ARQC does not verify. Wallets use a token with the token service's keys, which a test host cannot have"
					: "Host: the card's ARQC does not verify with the issuer keys";
				Set(o, false, "DECLINED", "05", why); return;
			}
			string approved = type switch
			{
				TxnType.PreAuth => "Pre-authorisation approved; the amount is held",
				TxnType.Balance when issuer?.Card != null => "Balance inquiry approved: " + issuer.Reason,
				TxnType.Balance => "Balance inquiry approved (no issuer set-up for this BIN, so no balance is returned)",
				_ => "Approved online"
			};
			if (contactless) { Set(o, true, "APPROVED", "00", approved + " (contactless)"); o.AuthCode = AuthCode(t); return; }
			if (cid2 == "4") { Set(o, true, "APPROVED", "00", approved + (t.TcVerified ? "; TC verified" : "")); o.AuthCode = AuthCode(t); return; }
			if (cid2 == "0") { Set(o, false, "DECLINED", "00", "Host approved but the card declined at completion (AAC on the 2nd GENERATE AC); a reversal is due"); return; }
			Set(o, false, "DECLINED", "00", "The card did not complete the transaction");
		}

		// Visa PVV: PVKI (1 digit) + PVV (4) at the start of the track 2 discretionary data.
		public static string HostPinCheck(string? track2, string pvk, string pin)
		{
			if (pvk.Length != 32 || !HexUtil.IsHex(pvk)) return "NOT VERIFIED (no PVK in the key profile)";
			string t2 = (track2 ?? "").TrimEnd('F', 'f');
			int d = t2.IndexOfAny(new[] { 'D', 'd' });
			if (d < 0 || t2.Length < d + 1 + 7 + 5) return "NOT VERIFIED (no PVV in the track 2 data)";
			string pan = t2.Substring(0, d), dd = t2.Substring(d + 8);
			if (!char.IsDigit(dd[0])) return "NOT VERIFIED (no PVKI in the track 2 data)";
			try { return EmvCrypto.Pvv(pan, dd[0], pin, pvk) == dd.Substring(1, 4) ? "VERIFIED" : "INCORRECT"; }
			catch (System.Security.Cryptography.CryptographicException) { return "NOT VERIFIED (the PVK cannot be used)"; }
		}

		public static bool LostInField(string message) => message.Contains("with 6300") || message.Contains("with 6F00") || message.Contains("with 6401") || message.Contains("with 6581");

		// "tag=value" lines (and FLOOR / TAC_* keys), as on the Card Reader screen.
		public static void ApplyTerminalData(ReadOptions o, string text)
		{
			static string Hex(string v) => new string(v.Trim().Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
			foreach (var line in text.Split('\n'))
			{
				int eq = line.IndexOf('=');
				if (eq <= 0) continue;
				string key = line.Substring(0, eq).Trim().ToUpperInvariant(), value = Hex(line.Substring(eq + 1));
				switch (key)
				{
					case "FLOOR": if (value.Length == 12) o.FloorLimit = value; break;
					case "TAC_DENIAL": if (value.Length == 10) o.TacDenial = value; break;
					case "TAC_ONLINE": if (value.Length == 10) o.TacOnline = value; break;
					case "TAC_DEFAULT": if (value.Length == 10) o.TacDefault = value; break;
					default: if (Hex(key) == key && key.Length >= 2 && value.Length % 2 == 0) o.Terminal[key] = value; break;
				}
			}
		}

		private static bool IsWallet(CardReadResult r) => r.Image != null && Wallet(r.Image).IsDevice;

		// ── Host-only types: void and pre-authorisation completion ───────────
		public static TerminalOutcome Void(TerminalOutcome original, TerminalRequest req, IssuerStore? issuer = null)
		{
			issuer ??= IssuerStore.Current;
			var o = Copy(original, req);
			if (original.Voided) Set(o, false, "DECLINED", "12", "This transaction is already voided");
			else if (!original.Approved) Set(o, false, "DECLINED", "12", "Only an approved transaction can be voided");
			else { original.Voided = true; Set(o, true, "VOIDED", "00", $"{TypeName(original.Request.Type)} of {Money(original.Total, original.Request.Currency)} reversed (auth code {original.AuthCode})"); o.AuthCode = original.AuthCode; }
			o.Messages = Iso8583.Build(o);
			if (original.Issuer != null || original.IssuerCardId.Length > 0) IssuerHost.Void(issuer, original, o);
			o.Receipt = Receipt(o);
			return o;
		}

		public static TerminalOutcome Complete(TerminalOutcome preAuth, TerminalRequest req, IssuerStore? issuer = null)
		{
			issuer ??= IssuerStore.Current;
			var o = Copy(preAuth, req);
			if (preAuth.Request.Type != TxnType.PreAuth || !preAuth.Approved || preAuth.Voided) Set(o, false, "DECLINED", "12", "No open pre-authorisation to complete");
			else if (preAuth.Completed) Set(o, false, "DECLINED", "12", "This pre-authorisation is already completed");
			else if (req.AmountMinor <= 0 || req.AmountMinor > preAuth.Request.AmountMinor) Set(o, false, "DECLINED", "13", $"The completion amount must be more than zero and at most the held {Money(preAuth.Request.AmountMinor, preAuth.Request.Currency)}");
			else { preAuth.Completed = true; Set(o, true, "APPROVED", "00", $"Completion of the pre-authorisation (auth code {preAuth.AuthCode}); the rest of the hold is released"); o.AuthCode = preAuth.AuthCode; }
			o.Messages = Iso8583.Build(o);
			if (preAuth.Issuer != null || preAuth.IssuerCardId.Length > 0) IssuerHost.Complete(issuer, preAuth, o);
			o.Receipt = Receipt(o);
			return o;
		}

		private static TerminalOutcome Copy(TerminalOutcome src, TerminalRequest req)
		{
			req.Original = src; req.Currency = src.Request.Currency; req.Country = src.Request.Country;
			if (req.Type == TxnType.Void) req.AmountMinor = src.Total;
			return new TerminalOutcome { Request = req, MaskedPan = src.MaskedPan, Label = src.Label, Entry = "NO CARD (host only)", Cvm = "—" };
		}

		private static void Set(TerminalOutcome o, bool ok, string result, string rc, string reason) { o.Approved = ok; o.Result = result; o.ResponseCode = rc; o.Reason = reason; }

		// A simulated host's approval code: six digits derived from the ARQC.
		private static string AuthCode(LiveTransactionResult t)
		{
			string h = HexUtil.Sha1(t.Arqc + t.Atc);
			return new string(h.Where(char.IsDigit).Take(6).ToArray()).PadRight(6, '0');
		}

		// ── Mobile wallet detection ──────────────────────────────────────────
		// Visa: 9F6E Form Factor Indicator, byte 1 bits 5-1 the device type (00 =
		// card); 9F6C CTQ byte 2 bit 8 "Consumer Device CVM performed".
		// Mastercard: 9F6E Third Party Data, device type (2 ASCII characters
		// after country and unique identifier, "00" = card); DF4B POS
		// Cardholder Interaction Information present only on mobile.
		public static WalletInfo Wallet(CardImage img)
		{
			string aid = (img.Aid ?? "").ToUpperInvariant();
			string? ffi = img.First("9F6E"), ctq = img.First("9F6C"), pcii = img.First("DF4B");
			bool cdcvm = false; var ev = new List<string>();
			if (aid.StartsWith("A000000003"))
			{
				if (ctq is { Length: >= 4 } && HexUtil.IsHex(ctq) && (Convert.ToByte(ctq.Substring(2, 2), 16) & 0x80) != 0) { cdcvm = true; ev.Add($"9F6C {ctq}: consumer device CVM performed"); }
				if (ffi is { Length: >= 2 } && HexUtil.IsHex(ffi))
				{
					int dev = Convert.ToByte(ffi.Substring(0, 2), 16) & 0x1F;
					ev.Add($"9F6E {ffi}: device type {dev:X2}");
					if (dev != 0) return new WalletInfo(true, VisaDevice(dev), cdcvm, string.Join("; ", ev));
				}
				return new WalletInfo(cdcvm, cdcvm ? "Mobile device" : "Card", cdcvm, string.Join("; ", ev));
			}
			if (aid.StartsWith("A000000004"))
			{
				if (ffi is { Length: >= 12 } && HexUtil.IsHex(ffi) && (Convert.ToByte(ffi.Substring(4, 2), 16) & 0x80) == 0)
				{
					string dt = Ascii(ffi.Substring(8, 4));
					ev.Add($"9F6E {ffi}: device type \"{dt}\"");
					if (dt.Length == 2 && dt != "00") return new WalletInfo(true, McDevice(dt), pcii != null, string.Join("; ", ev));
				}
				if (pcii is { Length: > 0 }) { ev.Add($"DF4B {pcii}: POS cardholder interaction information (mobile)"); return new WalletInfo(true, "Mobile device", true, string.Join("; ", ev)); }
			}
			return new WalletInfo(false, "Card", false, string.Join("; ", ev));
		}

		private static string VisaDevice(int d) => d switch
		{
			1 => "Mini card", 2 => "Non-card form factor", 3 => "Consumer mobile phone", 4 => "Key fob", 5 => "Watch / wristband",
			_ => $"Non-card device (type {d:X2})"
		};

		private static string McDevice(string d) => d switch
		{
			"01" => "Mobile phone", "02" => "Key fob", "03" => "Watch", "04" => "Mobile tag", "05" => "Wristband", "06" => "Phone case", "07" => "Tablet",
			_ => $"Non-card device (type {d})"
		};

		private static string CvmText(LiveTransactionResult? t)
		{
			string s = t?.Read.Stages.LastOrDefault(x => x.Name.StartsWith("Cardholder verification"))?.Summary ?? "";
			if (s.Contains("PIN verified", StringComparison.OrdinalIgnoreCase) || s.Contains("PIN OK", StringComparison.OrdinalIgnoreCase)) return "PIN VERIFIED";
			if (s.Contains("Online PIN", StringComparison.OrdinalIgnoreCase)) return "ONLINE PIN (host not connected)";
			if (s.Contains("Signature", StringComparison.OrdinalIgnoreCase)) return "SIGNATURE REQUIRED";
			if (s.Contains("No CVM", StringComparison.OrdinalIgnoreCase)) return "NO CVM REQUIRED";
			if (s.Contains("not entered", StringComparison.OrdinalIgnoreCase) || s.Contains("none typed", StringComparison.OrdinalIgnoreCase)) return "PIN NOT ENTERED";
			if (s.Contains("Wrong PIN", StringComparison.OrdinalIgnoreCase)) return "WRONG PIN";
			return s.Length > 0 ? s.ToUpperInvariant() : "—";
		}

		public static string Money(long minor, string currency) =>
			$"{(TransactionReport.CurrencyText(currency) is var c && c.Contains('(') ? c.Substring(c.IndexOf('(') + 1, 3) : currency)} {minor / 100}.{minor % 100:D2}";

		public static string Receipt(TerminalOutcome o)
		{
			var r = o.Request; var t = o.Txn; var read = t?.Read;
			const int W = 38;
			var sb = new StringBuilder();
			void Center(string s) => sb.AppendLine(s.Length >= W ? s : new string(' ', (W - s.Length) / 2) + s);
			void Pair(string k, string v) => sb.AppendLine(k + new string(' ', Math.Max(1, W - k.Length - v.Length)) + v);
			Center("TEST TERMINAL");
			Center("Simulated host - not a real payment");
			sb.AppendLine(new string('-', W));
			Pair("DATE", o.When.ToString("dd/MM/yyyy")); Pair("TIME", o.When.ToString("HH:mm:ss"));
			Pair("TID", r.TerminalId);
			sb.AppendLine(new string('-', W));
			Center(TypeName(r.Type));
			sb.AppendLine();
			if (o.Label.Length > 0) Pair("CARD", o.Label.ToUpperInvariant());
			if (o.MaskedPan.Length > 0) Pair("PAN", o.MaskedPan);
			Pair("ENTRY", o.Entry.Length > W - 7 ? "WALLET" : o.Entry);
			if (o.Wallet is { IsDevice: true } w) Pair("DEVICE", w.Device.ToUpperInvariant());
			if (read?.Aid is { Length: > 0 } aid) Pair("AID", aid);
			if (t?.Atc is { Length: > 0 } atc) Pair("ATC", atc);
			if (t?.Arqc is { Length: > 0 } ac) Pair(t.Cid1.StartsWith("8") ? "ARQC" : t.Cid1.StartsWith("4") ? "TC" : "AAC", ac);
			if (t?.Tc is { Length: > 0 } tc) Pair(t.Cid2.StartsWith("4") ? "TC" : "AAC", tc);
			if (read?.Tvr is { Length: > 0 } tvr) Pair("TVR", tvr);
			if (r.Original is { } orig) Pair("ORIGINAL", $"{orig.When:HH:mm:ss} {orig.AuthCode}");
			sb.AppendLine(new string('-', W));
			if (NeedsAmount(r.Type) || r.Type == TxnType.Void)
			{
				if (r.Type == TxnType.Cashback)
				{
					Pair("PURCHASE", Money(r.AmountMinor, r.Currency));
					Pair("CASHBACK", Money(r.CashbackMinor, r.Currency));
				}
				string label = r.Type switch { TxnType.Refund => "REFUND", TxnType.Void => "VOID", TxnType.PreAuth => "HELD", TxnType.Deposit => "DEPOSIT", _ => "TOTAL" };
				Pair(label, (r.Type is TxnType.Refund or TxnType.Void ? "-" : "") + Money(o.Total, r.Currency));
				sb.AppendLine(new string('-', W));
			}
			if (r.Type == TxnType.Balance && o.Approved) { Pair("BALANCE", "N/A (test host)"); sb.AppendLine(new string('-', W)); }
			Center(o.Result);
			if (o.ResponseCode.Length > 0) Pair("RESPONSE CODE", o.ResponseCode);
			if (o.AuthCode.Length > 0) Pair("AUTH CODE", o.AuthCode);
			if (o.Messages.Count > 0) { Pair("STAN", o.Stan); Pair("RRN", o.Rrn); }
			Pair("CVM", o.Cvm);
			if (o.Cvm == "SIGNATURE REQUIRED") { sb.AppendLine(); sb.AppendLine("SIGNATURE: ____________________"); }
			sb.AppendLine();
			foreach (var line in Wrap(o.Reason, W)) sb.AppendLine(line);
			sb.AppendLine();
			Center("*** MERCHANT COPY ***");
			return sb.ToString();
		}

		private static IEnumerable<string> Wrap(string text, int width)
		{
			var line = new StringBuilder();
			foreach (var w in text.Split(' '))
			{
				if (line.Length + w.Length + 1 > width && line.Length > 0) { yield return line.ToString(); line.Clear(); }
				if (line.Length > 0) line.Append(' ');
				line.Append(w);
			}
			if (line.Length > 0) yield return line.ToString();
		}

		private static string Ascii(string? hex)
		{
			if (hex == null || !HexUtil.IsHex(hex)) return "";
			try { return Encoding.ASCII.GetString(HexUtil.Bytes(hex)).Trim(); } catch { return ""; }
		}
	}

	// ── The screen ───────────────────────────────────────────────────────────
	// Screens > Card > Transaction: a handheld terminal driven by its keypad.
	// Menu (pick a type with a digit) → amount → PRESENT CARD (insert in the
	// chip reader or tap the contactless one, a phone wallet included) → the
	// card is processed → ENTER PIN on the terminal's keypad if the card asks
	// → APPROVED / DECLINED → REMOVE CARD → the receipt prints on the right.
	public sealed class TransactionScreen : UserControl
	{
		private enum Step { Menu, Amount, Cashback, Confirm, Card, Processing, Pin, Result }

		private readonly PosTerminalView _pos;
		private readonly TextBox _country, _currency, _tid, _imk, _cvmLimit;
		private readonly Label _imkLabel;
		private readonly ComboBox _iface;
		private readonly Button _save;
		private readonly TextBox _receipt;
		private readonly RichTextBox _steps;
		private readonly ListView _log;
		private readonly List<TerminalOutcome> _history = new();
		private readonly System.Windows.Forms.Timer _print = new() { Interval = 35 };
		private string[] _printLines = Array.Empty<string>();
		private int _printed;

		private Step _step = Step.Menu;
		private int _menuPage;
		private TxnType _type = TxnType.Purchase;
		private long _minor, _cashback;
		private TerminalOutcome? _target;                       // void / completion
		private CancellationTokenSource? _cts;
		private string _pin = "";
		private string? _pinResult;
		private ManualResetEventSlim? _pinDone;
		private System.Windows.Forms.Timer? _back;

		public KeyProfileStore KeyStore { get; set; } = KeyProfileStore.Current;
		public Func<string, string, RsaPublicKey?> CaLookup { get; set; } = (rid, index) => CaKeyStore.Current.Find(rid, index)?.Key;
		public Func<IReadOnlyList<string>> ListReaders { get; set; } = () => Pcsc.ListReaders();
		public Func<string, ICardTransport> Connect { get; set; } = name => Pcsc.Connect(name);

		private static readonly (TxnType Type, string Label)[] Page1 =
		{
			(TxnType.Purchase, "Purchase"), (TxnType.Cash, "Cash advance"), (TxnType.Cashback, "Purchase + cashback"),
			(TxnType.Refund, "Refund"), (TxnType.Balance, "Balance inquiry"), (TxnType.PreAuth, "Pre-authorisation"),
			(TxnType.Completion, "Pre-auth completion"), (TxnType.Void, "Void"), (TxnType.QuasiCash, "Quasi-cash")
		};
		private static readonly (TxnType Type, string Label)[] Page2 =
		{
			(TxnType.Deposit, "Cash deposit"), (TxnType.PinUnblock, "PIN unblock (script)"), (TxnType.AppUnblock, "Application unblock (script)")
		};

		public TransactionScreen()
		{
			Dock = DockStyle.Fill; BackColor = UiKit.Canvas; Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);
			var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Color.Transparent };
			grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, PosTerminalView.DeviceWidth + 60));
			grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

			_pos = new PosTerminalView { Dock = DockStyle.Fill, BackColor = Theme.P.Canvas, Margin = new Padding(0, 0, Theme.S.Md, 0) };
			UiKit.Themed(_pos, c => c.BackColor = Theme.P.Canvas);
			_pos.KeyPressed += OnKey;
			grid.Controls.Add(_pos, 0, 0);

			// Right: terminal settings, receipt, log.
			var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, BackColor = Color.Transparent };
			right.RowStyles.Add(new RowStyle(SizeType.Absolute, 140));
			right.RowStyles.Add(new RowStyle(SizeType.Percent, 72));
			right.RowStyles.Add(new RowStyle(SizeType.Percent, 28));

			_country = UiKit.Field("0784", 4); _country.Text = "0784";
			_currency = UiKit.Field("0784", 4); _currency.Text = "0784";
			_tid = UiKit.Field("TEST0001", 8); _tid.Text = "TEST0001";
			_cvmLimit = UiKit.Field("500.00", 12); _cvmLimit.Text = "500.00";
			_imk = UiKit.Field("32 or 48 hex (test keys only)", 48); _imk.UseSystemPasswordChar = true;
			_imkLabel = UiKit.FieldLabel("Test IMK-AC (when no key profile)");
			KeyFieldCheck.Attach(_imk, _imkLabel);
			// The same default test IMK as the Card Reader and Certification screens,
			// so a card that transacts there transacts here without any set-up.
			_imk.Text = CertificationForm.DefaultImk;
			_currency.TextChanged += (s, e) => { if (_step is Step.Menu or Step.Amount or Step.Cashback) Render(); };
			_iface = UiKit.Dropdown();
			_iface.Items.AddRange(new object[] { "Insert or tap (any reader)", "Insert (contact reader)", "Tap (contactless reader, card or wallet)" });
			_iface.SelectedIndex = 0;
			var settings = UiKit.SectionCard("Terminal settings", out var sbody);
			settings.Margin = new Padding(0, 0, 0, Theme.S.Md);
			sbody.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Sm);
			var row = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 6, AutoSize = true, BackColor = Color.Transparent };
			row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));
			for (int i = 0; i < 4; i++) row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12));
			row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
			Control Block(string label, Control input) { var b = UiKit.FieldBlock(UiKit.FieldLabel(label), input, ""); b.Dock = DockStyle.Fill; b.Margin = new Padding(0, 0, Theme.S.Sm, 0); return b; }
			row.Controls.Add(Block("Card entry", UiKit.ComboShell(_iface)), 0, 0);
			row.Controls.Add(Block("Terminal country", UiKit.InputShell(_country)), 1, 0);
			row.Controls.Add(Block("Currency", UiKit.InputShell(_currency)), 2, 0);
			row.Controls.Add(Block("Terminal ID", UiKit.InputShell(_tid)), 3, 0);
			var imkBlock = UiKit.FieldBlock(_imkLabel, UiKit.InputShell(_imk), ""); imkBlock.Dock = DockStyle.Fill;
			row.Controls.Add(Block("Contactless CVM limit", UiKit.InputShell(_cvmLimit)), 4, 0);
			row.Controls.Add(imkBlock, 5, 0);
			sbody.Controls.Add(row);
			settings.Dock = DockStyle.Fill;
			right.Controls.Add(settings, 0, 0);

			_save = UiKit.GhostButton("Save report…", 150, Glyph.Report, "Save the full EMV report of the selected transaction (.docx or .pdf)");
			_save.Enabled = false;
			_save.Click += (s, e) => SaveReport();
			var addCard = UiKit.GhostButton("Set up issuer…", 150, Glyph.Issuer, "Set up the issuer for the selected transaction's card: card range, card record, key profile (IMK, PVK) and PIN data");
			addCard.Click += (s, e) =>
			{
				var sel = _log.SelectedItems.Count > 0 ? _log.SelectedItems[0].Tag as TerminalOutcome : _history.FirstOrDefault(h => h.Txn != null);
				if (sel?.Txn?.Read.Image?.PanDigits == null) { Msg.Show("Select a transaction that read a card.", "Set up issuer", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
				using var dlg = new IssuerQuickSetupDialog(sel);
				dlg.ShowDialog(FindForm());
			};
			var receiptCard = UiKit.SectionCard("Receipt", out var rb, addCard, _save);
			rb.Padding = new Padding(Theme.S.Md);
			var paper = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(232, 232, 228), Padding = new Padding(0) };
			_receipt = new TextBox { Dock = DockStyle.Right, Width = 380, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = UiFonts.Get("Consolas", 9.5f), BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(255, 254, 248), ForeColor = Color.FromArgb(40, 40, 40) };
			var paperHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(232, 232, 228), Padding = new Padding(24, 10, 24, 10) };
			var sheet = new Panel { Dock = DockStyle.Left, Width = 404, BackColor = Color.FromArgb(255, 254, 248), Padding = new Padding(12, 10, 12, 10) };
			_receipt.Dock = DockStyle.Fill;
			sheet.Controls.Add(_receipt);
			paperHost.Controls.Add(sheet);
			// Every step of the selected transaction, beside the receipt.
			var stepsHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 0, 0), BackColor = Color.Transparent };
			_steps = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, WordWrap = false, ScrollBars = RichTextBoxScrollBars.Both, DetectUrls = false };
			var stepsSheet = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(10, 8, 6, 6) };
			stepsSheet.Controls.Add(_steps);
			stepsHost.Controls.Add(stepsSheet);
			paperHost.Controls.Add(stepsHost);
			stepsHost.BringToFront();
			rb.Controls.Add(paperHost);
			right.Controls.Add(receiptCard, 0, 1);

			var logCard = UiKit.SectionCard("Transaction log (this session)", out var lb);
			logCard.Margin = new Padding(0, Theme.S.Md, 0, 0);
			lb.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);
			_log = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable };
			foreach (var (n, w) in new[] { ("Time", 80), ("Card", 160), ("Entry", 120), ("Type", 160), ("Amount", 110), ("Result", 100), ("MTI", 110), ("RC", 44), ("STAN", 70), ("Reason", 420) }) _log.Columns.Add(n, w);
			UiKit.StyleList(_log, 5, item => item.Tag is TerminalOutcome { Approved: true } ? Theme.Status.Pass : Theme.Status.Fail);
			_log.SelectedIndexChanged += (s, e) => { if (_log.SelectedItems.Count > 0 && _log.SelectedItems[0].Tag is TerminalOutcome o) { StopPrint(); _receipt.Text = o.Receipt.Replace("\n", Environment.NewLine); ShowSteps(o); _save.Enabled = o.Txn != null; } };
			lb.Controls.Add(UiKit.Sunken(_log, 1));
			right.Controls.Add(logCard, 0, 2);
			grid.Controls.Add(right, 1, 0);
			Controls.Add(grid);

			_print.Tick += (s, e) => PrintTick();
			Disposed += (s, e) => { _print.Dispose(); _back?.Dispose(); _cts?.Cancel(); _pinDone?.Set(); };
			ToMenu();
		}

		public string DisplayText => _pos.ScreenText;
		public IReadOnlyList<TerminalOutcome> History => _history;
		public PosTerminalView Terminal => _pos;
		public string ReceiptText => _receipt.Text;

		// ── Keypad ───────────────────────────────────────────────────────────
		public void Press(string key) => OnKey(key);

		private void OnKey(string k)
		{
			bool digit = k.Length == 1 && char.IsDigit(k[0]);
			switch (_step)
			{
				case Step.Menu:
					if (digit) Choose(k[0] - '0');
					else if (k == "CANCEL") ToMenu();
					else if (k == "CLEAR") { _menuPage = 0; Render(); }
					break;
				case Step.Amount:
				case Step.Cashback:
					ref long v = ref (_step == Step.Amount ? ref _minor : ref _cashback);
					if (digit) { if (v < 999_999_999) v = v * 10 + (k[0] - '0'); }
					else if (k == "CLEAR") v /= 10;
					else if (k == "CANCEL") { if (_type == TxnType.Purchase && _minor == 0) ShowMenu(); else ToMenu(); return; }
					else if (k is "*" or "#") { ShowMenu(); return; }
					else if (k == "ENTER") { AmountEntered(); return; }
					Render();
					break;
				case Step.Confirm:
					if (k == "ENTER") Confirmed();
					else if (k == "CANCEL") ToMenu();
					break;
				case Step.Card:
					if (k == "CANCEL") _cts?.Cancel();
					break;
				case Step.Pin:
					if (digit && _pin.Length < 12) _pin += k;
					else if (k == "CLEAR") _pin = _pin.Length > 0 ? _pin[..^1] : "";
					else if (k == "ENTER" && _pin.Length >= 4) { _pinResult = _pin; _pinDone?.Set(); return; }
					else if (k == "CANCEL") { _pinResult = null; _pinDone?.Set(); return; }
					RenderPin(_pinMessage);
					break;
				case Step.Result:
					if (k is "ENTER" or "CANCEL") ToMenu();
					break;
			}
		}

		private void Choose(int n)
		{
			if (_menuPage == 0 && n == 0) { _menuPage = 1; Render(); return; }
			if (_menuPage == 1 && n == 0) { _menuPage = 0; Render(); return; }
			var page = _menuPage == 0 ? Page1 : Page2;
			if (n < 1 || n > page.Length) return;
			Select(page[n - 1].Type);
		}

		// Picks the type and moves to its first input, as the menu does.
		public void Select(TxnType type)
		{
			_type = type; _minor = 0; _cashback = 0; _target = null;
			if (type == TxnType.Void)
			{
				_target = _history.FirstOrDefault(h => h.Approved && !h.Voided && h.Request.Type is not (TxnType.Void or TxnType.Balance or TxnType.PinUnblock or TxnType.AppUnblock));
				if (_target == null) { Message("VOID", "NO TRANSACTION TO VOID", "Only an approved transaction of this session can be voided"); return; }
				_step = Step.Confirm; Render(); return;
			}
			if (type == TxnType.Completion)
			{
				_target = _history.FirstOrDefault(h => h.Request.Type == TxnType.PreAuth && h.Approved && !h.Voided && !h.Completed);
				if (_target == null) { Message("PRE-AUTH COMPLETION", "NO OPEN PRE-AUTH", "Run a pre-authorisation first"); return; }
				_minor = _target.Request.AmountMinor;
			}
			_step = TerminalEngine.NeedsAmount(type) ? Step.Amount : Step.Confirm;
			Render();
		}

		public void SetAmount(long minor, TxnType type = TxnType.Purchase, long cashbackMinor = 0)
		{
			Select(type);
			_minor = minor; _cashback = cashbackMinor;
			Render();
		}

		private void AmountEntered()
		{
			if (_step == Step.Amount && _minor <= 0) return;
			if (_step == Step.Amount && _type == TxnType.Cashback) { _step = Step.Cashback; Render(); return; }
			if (_step == Step.Cashback && _cashback <= 0) return;
			if (_type == TxnType.Completion) { HostOnly(); return; }
			Start();
		}

		private void Confirmed()
		{
			if (_type == TxnType.Void) HostOnly();
			else Start();
		}

		public void ShowMenu() { _step = Step.Menu; _menuPage = 0; _minor = 0; _cashback = 0; _target = null; Render(); }

		private void ToMenu()
		{
			_back?.Stop();
			_menuPage = 0; _minor = 0; _cashback = 0; _target = null;
			_pos.SetLeds(0); _pos.SetPrompt(false, false);
			Select(TxnType.Purchase);       // like a POS: ready for a sale amount; * opens the menu
		}

		private void Message(string title, string big, string small)
		{
			_step = Step.Result;
			_pos.SetScreen(new PosLine(title, PosSize.Normal, Ink: PosInk.Accent), new PosLine(""), new PosLine(big, PosSize.Large, Ink: PosInk.Fail), new PosLine(small, PosSize.Small, Ink: PosInk.Dim), new PosLine(""), new PosLine("Press ENTER", PosSize.Small, Ink: PosInk.Dim));
		}

		private string Cur => _currency.Text.Trim().PadLeft(4, '0');
		private string Amount(long m) => TerminalEngine.Money(m, Cur);

		private void Render()
		{
			_pos.Title = $"TEST TERMINAL  {_tid.Text.Trim()}";
			switch (_step)
			{
				case Step.Menu:
				{
					var page = _menuPage == 0 ? Page1 : Page2;
					var lines = new List<PosLine> { new("SELECT TRANSACTION", PosSize.Normal, Ink: PosInk.Accent) };
					for (int i = 0; i < page.Length; i++) lines.Add(new PosLine($"{i + 1}  {page[i].Label}", PosSize.Small, HorizontalAlignment.Left));
					lines.Add(new PosLine(_menuPage == 0 ? "0  More…" : "0  Back", PosSize.Small, HorizontalAlignment.Left, PosInk.Dim));
					_pos.SetScreen(lines.ToArray());
					break;
				}
				case Step.Amount:
					_pos.SetScreen(new PosLine(TerminalEngine.TypeName(_type), Ink: PosInk.Accent), new PosLine(""),
						new PosLine(_type == TxnType.Completion ? $"FINAL AMOUNT (held {Amount(_target!.Request.AmountMinor)})" : "ENTER AMOUNT", PosSize.Small, Ink: PosInk.Dim),
						new PosLine(Amount(_minor), PosSize.Large, HorizontalAlignment.Right), new PosLine(""),
						new PosLine("ENTER  ok    CLEAR  ‹    CANCEL  ✕    *  MENU", PosSize.Small, Ink: PosInk.Dim));
					break;
				case Step.Cashback:
					_pos.SetScreen(new PosLine(TerminalEngine.TypeName(_type), Ink: PosInk.Accent), new PosLine($"Purchase {Amount(_minor)}", PosSize.Small, Ink: PosInk.Dim),
						new PosLine("ENTER CASHBACK", PosSize.Small, Ink: PosInk.Dim),
						new PosLine(Amount(_cashback), PosSize.Large, HorizontalAlignment.Right), new PosLine(""),
						new PosLine("ENTER  ok    CLEAR  ‹    CANCEL  ✕    *  MENU", PosSize.Small, Ink: PosInk.Dim));
					break;
				case Step.Confirm:
					if (_type == TxnType.Void && _target != null)
						_pos.SetScreen(new PosLine("VOID", Ink: PosInk.Accent), new PosLine(""),
							new PosLine($"{TerminalEngine.TypeName(_target.Request.Type)}", PosSize.Small), new PosLine(Amount(_target.Total), PosSize.Large),
							new PosLine($"{_target.MaskedPan}  AUTH {_target.AuthCode}", PosSize.Small, Ink: PosInk.Dim), new PosLine(""),
							new PosLine("ENTER  void      CANCEL  keep", PosSize.Small, Ink: PosInk.Dim));
					else
						_pos.SetScreen(new PosLine(TerminalEngine.TypeName(_type), Ink: PosInk.Accent), new PosLine(""),
							new PosLine(_type == TxnType.Balance ? "No amount: the card asks the issuer" : "The issuer sends a script to the card online", PosSize.Small, Ink: PosInk.Dim), new PosLine(""),
							new PosLine("ENTER  start      CANCEL  back", PosSize.Small, Ink: PosInk.Dim));
					break;
			}
		}

		private TerminalRequest Request() => new()
		{
			Type = _type, AmountMinor = _minor, CashbackMinor = _type == TxnType.Cashback ? _cashback : 0,
			Country = _country.Text.Trim().PadLeft(4, '0'), Currency = Cur, TerminalId = _tid.Text.Trim(), TestImkAc = _imk.Text.Trim(), ContactlessCvmLimitMinor = decimal.TryParse(_cvmLimit.Text.Trim(), out var cl) && cl >= 0 ? (long)Math.Round(cl * 100) : 50000,
			Interface = _iface.SelectedIndex switch { 1 => ReadInterface.Contact, 2 => ReadInterface.Contactless, _ => ReadInterface.Auto }
		};

		private void HostOnly()
		{
			var req = Request();
			var o = _type == TxnType.Void ? TerminalEngine.Void(_target!, req) : TerminalEngine.Complete(_target!, req);
			_pos.SetLeds(0); _pos.SetPrompt(false, false);
			_pos.SetScreen(new PosLine(TerminalEngine.TypeName(_type), Ink: PosInk.Accent), new PosLine(""), new PosLine("CONNECTING TO HOST…", PosSize.Normal, Ink: PosInk.Dim));
			Finish(o, Amount(o.Total));
		}

		private void Start()
		{
			if (KeyFieldCheck.Problem(_imk.Text) is { } keyProblem)
			{
				Message(TerminalEngine.TypeName(_type), "KEY ERROR", "Test IMK-AC: " + keyProblem);
				return;
			}
			var req = Request();
			_step = Step.Card;
			_cts = new CancellationTokenSource();
			var token = _cts.Token;
			string total = TerminalEngine.NeedsAmount(req.Type) ? Amount(req.AmountMinor + req.CashbackMinor) : "";
			string ask = req.Interface switch { ReadInterface.Contact => "INSERT CARD", ReadInterface.Contactless => "TAP CARD OR PHONE", _ => "INSERT, TAP OR SWIPE" };
			_pos.SetScreen(new PosLine(TerminalEngine.TypeName(req.Type), Ink: PosInk.Accent), new PosLine(total, PosSize.Large), new PosLine(""),
				new PosLine(ask == "INSERT, TAP OR SWIPE" ? "INSERT OR TAP CARD" : ask, PosSize.Normal), new PosLine(req.Interface == ReadInterface.Contact ? "Chip first, into the slot below" : "Card, phone or watch on the symbol above", PosSize.Small, Ink: PosInk.Dim),
				new PosLine(""), new PosLine("CANCEL  stop", PosSize.Small, Ink: PosInk.Dim));
			_pos.SetLeds(1);
			_pos.SetPrompt(req.Interface != ReadInterface.Contactless, req.Interface != ReadInterface.Contact);

			Task.Run(() =>
			{
				TerminalOutcome? last = null;
				var iface = req.Interface;
				for (int attempt = 0; attempt < 4 && !token.IsCancellationRequested; attempt++)
				{
					var o = Attempt(iface);
					if (o == null) return last;
					last = o;
					if (!o.TapAgain) return o;
					// Like a POS: ask for the card again; after three failed taps, ask for the chip.
					bool insert = attempt >= 2 && HasContactReader();
					if (insert) { iface = ReadInterface.Contact; req.Interface = ReadInterface.Contact; }
					string again = insert ? "INSERT CARD" : "TAP AGAIN";
					UI(() =>
					{
						_step = Step.Card;
						try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
						_pos.SetLeds(1, fail: true); _pos.SetPrompt(insert, !insert);
						_pos.SetScreen(new PosLine(TerminalEngine.TypeName(req.Type), Ink: PosInk.Accent), new PosLine(total, PosSize.Large), new PosLine(""),
							new PosLine(again, PosSize.Normal, Ink: PosInk.Fail), new PosLine(insert ? "Contactless failed 3 times: insert the chip card" : "Hold the card flat on the reader until it beeps", PosSize.Small, Ink: PosInk.Dim),
							new PosLine(""), new PosLine("CANCEL  stop", PosSize.Small, Ink: PosInk.Dim));
					});
					Thread.Sleep(800);
				}
				return last;
			}, token).ContinueWith(t => UI(() =>
			{
				var o = t.IsCompletedSuccessfully ? t.Result : null;
				if (o == null) { _pos.SetLeds(0); _pos.SetPrompt(false, false); Message(TerminalEngine.TypeName(req.Type), "CANCELLED", "No card was presented"); return; }
				Finish(o, total);
			}));

			TerminalOutcome? Attempt(ReadInterface iface)
			{
				var card = WaitForCard(iface, token);
				if (card == null) return null;
				UI(() =>
				{
					_step = Step.Processing;
					_pos.SetPrompt(false, false); _pos.SetLeds(2, cycling: true);
					_pos.SetScreen(new PosLine(TerminalEngine.TypeName(req.Type), Ink: PosInk.Accent), new PosLine(total, PosSize.Large), new PosLine(""),
						new PosLine("PROCESSING", PosSize.Normal), new PosLine("Do not remove the card", PosSize.Small, Ink: PosInk.Dim));
				});
				using (card)
					return TerminalEngine.Run(card, req, KeyStore, CaLookup,
						onSection: s => UI(() => { if (_step == Step.Processing) _pos.SetScreen(new PosLine(TerminalEngine.TypeName(req.Type), Ink: PosInk.Accent), new PosLine(total, PosSize.Large), new PosLine(""), new PosLine("PROCESSING", PosSize.Normal), new PosLine(Pretty(s), PosSize.Small, Ink: PosInk.Dim)); }),
						askPin: (enciphered, tries) => AskPin(total, enciphered, tries, token),
						askOnlinePin: () => AskOnlinePin(total, token));
			}
		}

		private bool HasContactReader()
		{
			try { return ListReaders().Any(n => EmvCardReader.ReaderHint(n) != "contactless"); } catch { return false; }
		}

		private void UI(Action a) { if (IsDisposed) return; if (InvokeRequired) BeginInvoke(a); else a(); }

		// The first reader that answers with a card; Insert keeps to the chip
		// reader, Tap to the contactless one.
		private ICardTransport? WaitForCard(ReadInterface iface, CancellationToken token)
		{
			while (!token.IsCancellationRequested)
			{
				IReadOnlyList<string> readers;
				try { readers = ListReaders(); } catch { readers = Array.Empty<string>(); }
				foreach (var name in readers)
				{
					string? hint = EmvCardReader.ReaderHint(name);
					if (iface == ReadInterface.Contact && hint == "contactless") continue;
					if (iface == ReadInterface.Contactless && hint != "contactless") continue;
					try { return Connect(name); } catch { }
				}
				Thread.Sleep(300);
			}
			return null;
		}

		// PIN entry on the terminal's own keypad: the card's request waits here
		// until ENTER (4–12 digits) or CANCEL (PIN bypass).
		private string _pinMessage = "";
		public string? AskPin(string total, bool enciphered, string? tries, CancellationToken token = default) =>
			AskPinWith(total, PinPromptForm.Message(enciphered, tries), token);

		public string? AskOnlinePin(string total, CancellationToken token = default) =>
			AskPinWith(total, "Online PIN: sent enciphered to the issuer", token);

		private string? AskPinWith(string total, string message, CancellationToken token)
		{
			using var done = new ManualResetEventSlim(false);
			_pinDone = done; _pin = ""; _pinResult = null;
			_pinMessage = message;
			UI(() => { _step = Step.Pin; _pos.SetLeds(2); RenderPin(_pinMessage, total); });
			WaitHandle.WaitAny(new[] { done.WaitHandle, token.WaitHandle });
			_pinDone = null;
			string? pin = token.IsCancellationRequested ? null : _pinResult;
			UI(() => { _step = Step.Processing; _pos.SetLeds(2, cycling: true); _pos.SetScreen(new PosLine("PROCESSING", PosSize.Normal), new PosLine(pin == null ? "PIN bypassed" : "Verifying PIN…", PosSize.Small, Ink: PosInk.Dim)); });
			return pin;
		}

		private string _pinTotal = "";
		private void RenderPin(string message, string? total = null)
		{
			if (total != null) _pinTotal = total;
			_pos.SetScreen(new PosLine(_pinTotal, PosSize.Normal), new PosLine(""), new PosLine("ENTER PIN", PosSize.Normal, Ink: PosInk.Accent),
				new PosLine(_pin.Length == 0 ? "_ _ _ _" : new string('*', _pin.Length), PosSize.Large),
				new PosLine(message, PosSize.Small, Ink: PosInk.Dim), new PosLine("ENTER  ok    CLEAR  ‹    CANCEL  bypass", PosSize.Small, Ink: PosInk.Dim));
		}

		public void Finish(TerminalOutcome o, string total)
		{
			_history.Insert(0, o);
			_step = Step.Result;
			_pos.SetPrompt(false, false);
			_pos.SetLeds(4, fail: !o.Approved);
			var lines = new List<PosLine> { new(TerminalEngine.TypeName(o.Request.Type), Ink: PosInk.Accent), new(total, PosSize.Normal), new(""), new(o.Result, PosSize.Large, Ink: o.Approved ? PosInk.Ok : PosInk.Fail) };
			if (o.AuthCode.Length > 0) lines.Add(new PosLine($"AUTH CODE {o.AuthCode}", PosSize.Small));
			if (o.Wallet is { IsDevice: true } w) lines.Add(new PosLine($"{w.Device}{(w.DeviceCvm ? " · verified on device" : "")}", PosSize.Small, Ink: PosInk.Dim));
			lines.Add(new PosLine(o.Reason, PosSize.Small, Ink: PosInk.Dim));
			if (o.Entry == "CHIP") lines.Add(new PosLine("REMOVE CARD", PosSize.Normal, Ink: PosInk.Accent));
			_pos.SetScreen(lines.ToArray());
			try { if (o.Approved) System.Media.SystemSounds.Asterisk.Play(); else System.Media.SystemSounds.Hand.Play(); } catch { }

			var item = new ListViewItem(new[] { o.When.ToString("HH:mm:ss"), o.MaskedPan, o.Entry, TerminalEngine.TypeName(o.Request.Type), TerminalEngine.NeedsAmount(o.Request.Type) || o.Request.Type == TxnType.Void ? TerminalEngine.Money(o.Total, o.Request.Currency) : "—", o.Result,
				o.Messages.Count > 0 ? string.Join(" / ", o.Messages.Select(m => m.Mti).Where(m => m != "—")) : "none", o.ResponseCode, o.Messages.Count > 0 ? o.Stan : "", o.Reason }) { Tag = o };
			_log.Items.Insert(0, item);
			_save.Enabled = o.Txn != null;
			StartPrint(o.Receipt);
			ShowSteps(o);

			// Declined only because the host had no way to check the online PIN:
			// offer to set up the issuer for this card straight away.
			if (o.HostPin.StartsWith("NOT CHECKED") && o.Issuer == null && o.Txn?.Read.Image?.PanDigits != null && FindForm() is { Visible: true } form)
				BeginInvoke(() =>
				{
					if (Msg.Show("The online PIN was declined (55) because this card's BIN has no issuer set-up and no PIN key, so the host cannot check the PIN.\n\nSet up the issuer for this card now (card range, card record, key profile and a test PIN)?",
						"Set up issuer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
					using var dlg = new IssuerQuickSetupDialog(o);
					dlg.ShowDialog(form);
				});

			// Back to the menu after a pause, as a terminal does.
			_back?.Dispose();
			_back = new System.Windows.Forms.Timer { Interval = 8000 };
			_back.Tick += (s, e) => { _back?.Stop(); if (!IsDisposed && _step == Step.Result) ToMenu(); };
			_back.Start();
		}

		public string StepsText => _steps.Text;
		private void ShowSteps(TerminalOutcome o)
		{
			try { TransactionSteps.Render(_steps, TransactionSteps.Build(o)); }
			catch (Exception ex) { _steps.Text = "The steps could not be shown: " + ex.Message; }
		}

		// The receipt "prints" line by line.
		private void StartPrint(string text)
		{
			_printLines = text.Replace("\r", "").Split('\n');
			_printed = 0; _receipt.Text = "";
			if (!IsHandleCreated) { _receipt.Text = text.Replace("\n", Environment.NewLine); return; }
			_print.Start();
		}

		private void StopPrint() { _print.Stop(); }

		private void PrintTick()
		{
			if (_printed >= _printLines.Length) { _print.Stop(); return; }
			_receipt.AppendText((_printed > 0 ? Environment.NewLine : "") + _printLines[_printed++]);
		}

		private static string Pretty(string section)
		{
			string s = section.Trim();
			if (s.StartsWith("PASS ", StringComparison.OrdinalIgnoreCase) || s.StartsWith("READER", StringComparison.OrdinalIgnoreCase)) return "Processing…";
			return s.Length == 0 ? "Processing…" : char.ToUpperInvariant(s[0]) + s.Substring(1).ToLowerInvariant();
		}

		private void SaveReport()
		{
			var o = _log.SelectedItems.Count > 0 ? _log.SelectedItems[0].Tag as TerminalOutcome : _history.FirstOrDefault(h => h.Txn != null);
			if (o?.Txn == null) return;
			using var dlg = new SaveFileDialog { Title = "Save transaction report", Filter = "Word document (*.docx)|*.docx|PDF (*.pdf)|*.pdf", FileName = $"{(o.MaskedPan.Length > 0 ? o.MaskedPan : "card")}_{o.When:dd_MM_yyyy_HH_mm_ss}_{o.Result.Replace(' ', '_')}" };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			string verdict = $"{TerminalEngine.TypeName(o.Request.Type)}: {o.Result} — {o.Reason}";
			byte[] bytes = dlg.FilterIndex == 2 ? TransactionReport.BuildPdf(o.Txn.Read, o.Txn, verdict, o.Options, o.Keys, o.Messages) : TransactionReport.Build(o.Txn.Read, o.Txn, verdict, o.Options, o.Keys, o.Messages);
			File.WriteAllBytes(dlg.FileName, bytes);
		}
	}
}
