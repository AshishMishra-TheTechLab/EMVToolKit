using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	// ── Settings > Issuer Setup ──────────────────────────────────────────────
	// The issuer behind the Transaction tab's test host: card ranges (BIN,
	// PIN method, rules), the card records in each range with their account
	// (status, PIN data, balance, limits, a queued script), and the host log.
	// The keys stay in Issuer Keys. Synthetic test cards and test keys only.
	public sealed class IssuerSetupScreen : ListEditorScreen
	{
		private readonly IssuerStore _store;
		private IssuerBin? _bin;
		private IssuerCard? _card;

		private readonly CheckBox _declineUnchecked, _allowCl, _allowCash, _approveUnknown;
		private readonly TextBox _binNo, _binName, _pinLen, _decTable, _maxTries, _mcc, _countries;
		private readonly ComboBox _pinMethod;
		private readonly Button _saveBin, _newBin, _deleteBin;

		private readonly ListView _cards, _log;
		private readonly TextBox _pan, _psn, _expiry, _currency, _balance, _held, _limit, _cashLimit, _pvki, _pvv, _offset, _testPin;
		private readonly ComboBox _status, _script;
		private readonly Label _cardStatus;

		public IssuerSetupScreen(IssuerStore? store = null) : base("CARD RANGES", "ISSUER SETUP (TEST CARDS ONLY)")
		{
			_store = store ?? IssuerStore.Current;

			_declineUnchecked = Check("Decline an online PIN the host cannot check (no PIN key or PIN data): RC 55");
			_declineUnchecked.Checked = _store.Config.DeclineUncheckedPin;
			_declineUnchecked.CheckedChanged += (s, e) => { _store.Config.DeclineUncheckedPin = _declineUnchecked.Checked; SaveStore("Saved."); };
			UiKit.AddRow(Stack, _declineUnchecked);
			var tpk = UiKit.Hint($"PIN blocks (DE 52) use the test terminal PIN key, KCV {KeyProfileStore.Kcv(_store.Config.TerminalPinKey)}. Keys (IMK-AC, PVK …) come from Settings > Issuer Keys, by BIN.");
			tpk.Margin = new Padding(0, 0, 0, Theme.S.Md);
			UiKit.AddRow(Stack, tpk);

			// ── Card range ────────────────────────────────────────────────
			UiKit.AddRow(Stack, UiKit.SectionCaption("CARD RANGE"));
			_binNo = Field("BIN, 6 to 11 digits", 11); _binName = Field("Name, for example Test Visa debit");
			Row2("BIN", _binNo, "Name", _binName);
			_pinMethod = UiKit.Dropdown();
			_pinMethod.Items.AddRange(new object[] { "Visa PVV", "IBM 3624 offset", "None (PIN not checked)" });
			_pinLen = Field("4", 2); _decTable = Field("0123456789012345", 16); _maxTries = Field("3", 2);
			UiKit.AddRow(Stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("Online PIN method"), UiKit.ComboShell(_pinMethod), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("Decimalisation table (IBM 3624)"), UiKit.InputShell(_decTable), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("PIN tries before RC 75"), UiKit.InputShell(_maxTries), "")));
			_mcc = Field("Blocked merchant categories, for example 6010 6051"); _countries = Field("Blocked terminal countries, for example 0840");
			Row2("Blocked MCCs (RC 57)", _mcc, "Blocked countries (RC 62)", _countries);
			_allowCl = Check("Contactless allowed"); _allowCash = Check("Cash allowed (cash, quasi-cash, cashback)"); _approveUnknown = Check("Approve cards not on file (no status, PIN, balance checks)");
			var flags = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, Theme.S.Md) };
			flags.Controls.AddRange(new Control[] { _allowCl, _allowCash, _approveUnknown });
			UiKit.AddRow(Stack, flags);
			_saveBin = UiKit.PrimaryButton("Save range", 120); _newBin = UiKit.GhostButton("New range", 120); _deleteBin = UiKit.GhostButton("Delete range", 120, UiKit.Danger);
			Buttons.Controls.AddRange(new Control[] { _saveBin, _newBin, _deleteBin });
			_saveBin.Click += (s, e) => SaveBin();
			_newBin.Click += (s, e) => EditBin(null);
			_deleteBin.Click += (s, e) => DeleteBin();

			// ── Cards ─────────────────────────────────────────────────────
			UiKit.AddRow(Stack, UiKit.Divider());
			UiKit.AddRow(Stack, UiKit.SectionCaption("CARDS IN THIS RANGE"));
			_cards = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Height = 150, Dock = DockStyle.Top, HeaderStyle = ColumnHeaderStyle.Nonclickable, Margin = new Padding(0, 0, 0, Theme.S.Md) };
			foreach (var (n, w) in new[] { ("Card", 190), ("Status", 80), ("Balance", 110), ("Held", 90), ("PIN", 110), ("Tries", 50), ("Last ATC", 70), ("Script", 120) }) _cards.Columns.Add(n, w);
			_cards.SelectedIndexChanged += (s, e) => { if (_cards.SelectedItems.Count > 0) EditCard(_cards.SelectedItems[0].Tag as IssuerCard); };
			UiKit.AddRow(Stack, _cards);

			_pan = Field("Synthetic test PAN", 19); _psn = Field("01 (empty: any)", 2); _expiry = Field("YYMM (empty: from the card)", 4);
			UiKit.AddRow(Stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("PAN"), UiKit.InputShell(_pan), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("PSN"), UiKit.InputShell(_psn), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("Expiry"), UiKit.InputShell(_expiry), "")));
			_status = UiKit.Dropdown(); _status.Items.AddRange(Enum.GetNames<CardStatus>());
			_script = UiKit.Dropdown(); _script.Items.AddRange(new object[] { "None", "PIN unblock", "Application unblock" });
			_currency = Field("0784", 4);
			UiKit.AddRow(Stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("Status (Lost 41, Stolen 43, Blocked / Closed 62)"), UiKit.ComboShell(_status), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("Script for the next online transaction"), UiKit.ComboShell(_script), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("Account currency"), UiKit.InputShell(_currency), "")));
			_balance = Field("1000.00", 16); _held = Field("0.00", 16); _limit = Field("5000.00 (0 = no limit)", 16); _cashLimit = Field("2000.00 (0 = no limit)", 16);
			Row2("Balance (RC 51 when short)", _balance, "Held by pre-authorisations", _held);
			Row2("Daily purchase limit (RC 61)", _limit, "Daily cash limit (RC 61)", _cashLimit);
			_pvki = Field("1", 1); _pvv = Field("4 digits (empty: from track 2)", 4); _offset = Field("IBM 3624 PIN offset", 12);
			UiKit.AddRow(Stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("PVKI"), UiKit.InputShell(_pvki), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("PVV"), UiKit.InputShell(_pvv), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("PIN offset"), UiKit.InputShell(_offset), "")));
			_testPin = Field("Test PIN, 4 to 12 digits (not stored)", 12); _testPin.UseSystemPasswordChar = true;
			var setPin = UiKit.GhostButton("Set PIN", 110);
			setPin.Click += (s, e) => SetPin();
			UiKit.AddRow(Stack, UiKit.TwoColumns(UiKit.FieldBlock(UiKit.FieldLabel("Test PIN: computes the PVV or PIN offset with the PVK"), UiKit.InputShell(_testPin), ""), UiKit.ButtonRow(setPin), 70f));
			var saveCard = UiKit.PrimaryButton("Save card", 120); var newCard = UiKit.GhostButton("New card", 110);
			var resetTries = UiKit.GhostButton("Reset PIN tries", 140); var deleteCard = UiKit.GhostButton("Delete card", 120, UiKit.Danger);
			saveCard.Click += (s, e) => SaveCard(); newCard.Click += (s, e) => EditCard(null);
			resetTries.Click += (s, e) => { if (_card != null) { _card.PinTries = 0; SaveStore("PIN tries reset."); FillCards(_card); } };
			deleteCard.Click += (s, e) => DeleteCard();
			UiKit.AddRow(Stack, UiKit.ButtonRow(saveCard, newCard, resetTries, deleteCard));
			_cardStatus = UiKit.Hint("");
			UiKit.AddRow(Stack, _cardStatus);

			// ── Host log ──────────────────────────────────────────────────
			UiKit.AddRow(Stack, UiKit.Divider());
			UiKit.AddRow(Stack, UiKit.SectionCaption("HOST LOG (WHAT THE ISSUER SAW)"));
			_log = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Height = 200, Dock = DockStyle.Top, HeaderStyle = ColumnHeaderStyle.Nonclickable };
			foreach (var (n, w) in new[] { ("Time", 130), ("Card", 150), ("MTI", 100), ("Type", 130), ("Amount", 100), ("RC", 40), ("Auth", 70), ("Balance after", 110), ("Reason", 400) }) _log.Columns.Add(n, w);
			UiKit.AddRow(Stack, _log);
			var clearLog = UiKit.GhostButton("Clear host log", 140);
			clearLog.Click += (s, e) => { _store.Config.Log.Clear(); SaveStore("Host log cleared."); FillLog(); };
			UiKit.AddRow(Stack, UiKit.ButtonRow(clearLog));

			List.SelectedIndexChanged += (s, e) => { if (List.SelectedItem is IssuerBin b) EditBin(b); };
			IssuerStore.Changed += () => { if (!IsDisposed && IsHandleCreated) BeginInvoke(() => { FillCards(_card); FillLog(); }); };
			Fill();
		}

		private static CheckBox Check(string text)
		{
			var c = new CheckBox { Text = text, AutoSize = true, Font = UiFonts.Body, ForeColor = Theme.P.Ink, BackColor = Color.Transparent, Margin = new Padding(0, 0, Theme.S.Lg, Theme.S.Sm) };
			UiKit.Themed(c, x => x.ForeColor = Theme.P.Ink);
			return c;
		}

		public void Fill(string? select = null)
		{
			List.Items.Clear();
			foreach (var b in _store.Config.Bins) List.Items.Add(b);
			int at = select == null ? 0 : _store.Config.Bins.FindIndex(b => b.Bin == select);
			if (List.Items.Count > 0) List.SelectedIndex = Math.Max(0, at); else EditBin(null);
			FillLog();
		}

		private void EditBin(IssuerBin? b)
		{
			_bin = b;
			_binNo.Text = b?.Bin ?? ""; _binName.Text = b?.Name ?? "";
			_pinMethod.SelectedIndex = (int)(b?.PinMethod ?? PinMethod.VisaPvv) switch { 1 => 0, 2 => 1, _ => 2 };
			_decTable.Text = b?.DecTable ?? "0123456789012345"; _maxTries.Text = (b?.MaxPinTries ?? 3).ToString(); _pinLen.Text = (b?.PinLength ?? 4).ToString();
			_mcc.Text = string.Join(" ", b?.BlockedMcc ?? new()); _countries.Text = string.Join(" ", b?.BlockedCountries ?? new());
			_allowCl.Checked = b?.AllowContactless ?? true; _allowCash.Checked = b?.AllowCash ?? true; _approveUnknown.Checked = b?.ApproveUnknownCards ?? false;
			_deleteBin.Enabled = b != null;
			Status.Text = b == null ? "New card range: the test host runs the issuer checks for cards whose PAN starts with this BIN." : $"{_store.Config.Cards.Count(c => c.Pan.StartsWith(b.Bin))} card(s) in this range.";
			Status.ForeColor = UiKit.TextSecondary;
			FillCards(null);
		}

		private bool SaveBin()
		{
			string bin = new string(_binNo.Text.Where(char.IsDigit).ToArray());
			if (bin.Length is < 6 or > 11) { Say("The BIN is 6 to 11 digits.", true); return false; }
			if (!int.TryParse(_maxTries.Text.Trim(), out int tries) || tries < 0) { Say("PIN tries is a number (0 = no limit).", true); return false; }
			string dec = _decTable.Text.Trim();
			if (dec.Length != 16 || !dec.All(char.IsDigit)) { Say("The decimalisation table is 16 digits.", true); return false; }
			if (_store.Config.Bins.Any(b => b.Bin == bin && !ReferenceEquals(b, _bin))) { Say($"BIN {bin} is already set up.", true); return false; }
			var target = _bin ?? new IssuerBin();
			target.Bin = bin; target.Name = _binName.Text.Trim();
			target.PinMethod = _pinMethod.SelectedIndex switch { 0 => PinMethod.VisaPvv, 1 => PinMethod.Ibm3624, _ => PinMethod.None };
			target.DecTable = dec; target.MaxPinTries = tries; target.PinLength = int.TryParse(_pinLen.Text, out int pl) ? pl : 4;
			target.BlockedMcc = Items(_mcc.Text); target.BlockedCountries = Items(_countries.Text);
			target.AllowContactless = _allowCl.Checked; target.AllowCash = _allowCash.Checked; target.ApproveUnknownCards = _approveUnknown.Checked;
			if (_bin == null) _store.Config.Bins.Add(target);
			if (!SaveStore($"Saved card range {bin}.")) return false;
			Fill(bin);
			return true;
		}

		private void DeleteBin()
		{
			if (_bin == null) return;
			if (Msg.Show($"Delete the card range {_bin.Bin}? Its cards stay, but the host stops checking them.", "Issuer setup", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
			_store.Config.Bins.Remove(_bin);
			SaveStore("Card range deleted.");
			Fill();
		}

		// ── cards ─────────────────────────────────────────────────────────
		private IEnumerable<IssuerCard> CardsInRange() => _bin == null ? Enumerable.Empty<IssuerCard>() : _store.Config.Cards.Where(c => c.Pan.StartsWith(_bin.Bin, StringComparison.Ordinal));

		private void FillCards(IssuerCard? select)
		{
			_cards.BeginUpdate();
			_cards.Items.Clear();
			foreach (var c in CardsInRange())
			{
				string pin = c.Pvv.Length == 4 ? "PVV set" : c.PinOffset.Length > 0 ? "offset set" : "track 2 / none";
				var item = new ListViewItem(new[] { c.ToString(), c.Status.ToString(), Money(c.Balance, c), Money(c.Held, c), pin, c.PinTries.ToString(), c.LastAtc >= 0 ? c.LastAtc.ToString("X4") : "—", ScriptText(c.PendingScript) }) { Tag = c };
				_cards.Items.Add(item);
				if (ReferenceEquals(c, select)) item.Selected = true;
			}
			_cards.EndUpdate();
			if (_cards.SelectedItems.Count == 0) EditCard(select);
		}

		private void EditCard(IssuerCard? c)
		{
			_card = c;
			_pan.Text = c?.Pan ?? _bin?.Bin ?? ""; _psn.Text = c?.Psn ?? ""; _expiry.Text = c?.Expiry ?? "";
			_status.SelectedItem = (c?.Status ?? CardStatus.Active).ToString();
			_script.SelectedIndex = (int)(c?.PendingScript ?? ScriptChoice.None);
			_currency.Text = c?.Currency ?? "0784";
			_balance.Text = Major(c?.Balance ?? 100000); _held.Text = Major(c?.Held ?? 0);
			_limit.Text = Major(c?.DailyPurchaseLimit ?? 500000); _cashLimit.Text = Major(c?.DailyCashLimit ?? 200000);
			_pvki.Text = c?.Pvki ?? "1"; _pvv.Text = c?.Pvv ?? ""; _offset.Text = c?.PinOffset ?? ""; _testPin.Text = "";
			_cardStatus.Text = c == null ? "New card: synthetic test PAN. Run it once on the Transaction tab and use \"Add card to issuer\" to fill it from the card." : $"PIN tries {c.PinTries}; last ATC seen {(c.LastAtc >= 0 ? c.LastAtc.ToString("X4") : "none")}.";
		}

		private bool SaveCard()
		{
			if (_bin == null) { CardSay("Save the card range first.", true); return false; }
			string pan = new string(_pan.Text.Where(char.IsDigit).ToArray());
			if (pan.Length is < 12 or > 19 || !pan.StartsWith(_bin.Bin)) { CardSay($"The PAN is 12 to 19 digits and starts with the BIN {_bin.Bin}.", true); return false; }
			if (!Luhn(pan)) { CardSay("The PAN fails the Luhn check.", true); return false; }
			if (_psn.Text.Trim() is { Length: > 0 } psn && (psn.Length != 2 || !psn.All(char.IsDigit))) { CardSay("The PSN is 2 digits, or empty.", true); return false; }
			if (_expiry.Text.Trim() is { Length: > 0 } ex && (ex.Length != 4 || !ex.All(char.IsDigit))) { CardSay("Expiry is YYMM, or empty.", true); return false; }
			if (!TryMinor(_balance.Text, out long bal) || !TryMinor(_held.Text, out long held) || !TryMinor(_limit.Text, out long lim) || !TryMinor(_cashLimit.Text, out long cash)) { CardSay("Amounts are numbers like 1000.00.", true); return false; }
			if (_pvv.Text.Trim() is { Length: > 0 } pvv && (pvv.Length != 4 || !pvv.All(char.IsDigit))) { CardSay("The PVV is 4 digits, or empty.", true); return false; }
			if (_store.Config.Cards.Any(c => c.Pan == pan && c.Psn == _psn.Text.Trim() && !ReferenceEquals(c, _card))) { CardSay("This card is already on file.", true); return false; }
			var c = _card ?? new IssuerCard();
			c.Pan = pan; c.Psn = _psn.Text.Trim(); c.Expiry = _expiry.Text.Trim();
			c.Status = Enum.TryParse<CardStatus>(_status.SelectedItem as string, out var st) ? st : CardStatus.Active;
			c.PendingScript = (ScriptChoice)Math.Max(0, _script.SelectedIndex);
			c.Currency = _currency.Text.Trim().PadLeft(4, '0');
			c.Balance = bal; c.Held = held; c.DailyPurchaseLimit = lim; c.DailyCashLimit = cash;
			c.Pvki = _pvki.Text.Trim().Length == 1 ? _pvki.Text.Trim() : "1"; c.Pvv = _pvv.Text.Trim(); c.PinOffset = new string(_offset.Text.Where(char.IsDigit).ToArray());
			if (_card == null) _store.Config.Cards.Add(c);
			if (!SaveStore("Card saved.")) return false;
			FillCards(c);
			CardSay($"Saved {Sensitive.Pan(pan)}.");
			return true;
		}

		private void SetPin()
		{
			if (_bin == null || _card == null) { CardSay("Save the card first.", true); return; }
			var keys = KeyProfileStore.Current.ForPan(_card.Pan);
			string problem = IssuerHost.SetPin(_bin, _card, _testPin.Text.Trim(), keys?.Pvk ?? "");
			_testPin.Text = "";
			if (problem.Length > 0) { CardSay(problem, true); return; }
			SaveStore("PIN data set.");
			EditCard(_card); FillCards(_card);
			CardSay(_bin.PinMethod == PinMethod.VisaPvv ? "PVV computed from the test PIN and stored; the PIN itself is not stored." : "PIN offset computed from the test PIN and stored; the PIN itself is not stored.");
		}

		private void DeleteCard()
		{
			if (_card == null) return;
			if (Msg.Show($"Delete the card {Sensitive.Pan(_card.Pan)} from the issuer?", "Issuer setup", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
			_store.Config.Cards.Remove(_card);
			SaveStore("Card deleted.");
			FillCards(null);
		}

		private void FillLog()
		{
			_log.BeginUpdate();
			_log.Items.Clear();
			foreach (var e in Enumerable.Reverse(_store.Config.Log).Take(500))
				_log.Items.Add(new ListViewItem(new[] { e.When.ToString("dd-MM HH:mm:ss"), e.MaskedPan, e.Mti, TerminalEngine.TypeName(e.Type), e.Amount != 0 ? TerminalEngine.Money(e.Amount, e.Currency) : "—", e.Rc, e.AuthCode, e.CardId.Length > 0 ? TerminalEngine.Money(e.BalanceAfter, e.Currency) : "—", (e.Reversed ? "[reversed] " : "") + e.Reason }));
			_log.EndUpdate();
		}

		private bool SaveStore(string ok)
		{
			try { _store.Save(); Say(ok); return true; }
			catch (Exception ex) { Say("Could not save: " + ex.Message, true); return false; }
		}

		private void CardSay(string text, bool error = false) { _cardStatus.Text = text; _cardStatus.ForeColor = Theme.Fg(error ? Theme.Status.Fail : Theme.Status.Pass); }

		private static string ScriptText(ScriptChoice s) => s switch { ScriptChoice.PinUnblock => "PIN unblock", ScriptChoice.ApplicationUnblock => "App unblock", _ => "—" };
		private static string Money(long minor, IssuerCard c) => TerminalEngine.Money(minor, c.Currency);
		private static string Major(long minor) => $"{minor / 100}.{Math.Abs(minor % 100):D2}";
		private static bool TryMinor(string text, out long minor)
		{
			minor = 0;
			string t = text.Trim();
			if (t.Length == 0) return true;
			if (!decimal.TryParse(t, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d)) return false;
			minor = (long)Math.Round(d * 100);
			return true;
		}
		public static bool Luhn(string pan)
		{
			int sum = 0; bool dbl = false;
			for (int i = pan.Length - 1; i >= 0; i--) { int d = pan[i] - '0'; if (dbl) { d *= 2; if (d > 9) d -= 9; } sum += d; dbl = !dbl; }
			return sum % 10 == 0;
		}
	}
}
