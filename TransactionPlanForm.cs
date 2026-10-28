using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	// What the operator wants Run Transaction to do. Everything the dropdowns
	// configure can be switched off here for one run, and the magnetic-stripe
	// test cases can be switched on with the stripe data typed in.
	public sealed class TransactionPlan
	{
		public bool LegacyScriptMac;              // issuer script MAC over ATC || ARQC || header (the tool's pre-2026-10-26 order)
		public bool OfflinePinOffered;            // the box showed the PIN line (the CVM list wants an offline PIN)
		public bool Oda = true, OfflinePin = true, Transaction = true, IssuerAuthentication = true, SecondGenerateAc = true, Script = true, Magstripe;
		public string Pin = "";                  // PIN typed in the selection box (empty: keep the one on the tab)
		public ScriptChoice? ScriptOverride;     // the script the card's state calls for, when none was chosen on the tab
		public string Track1 = "", Track2 = "";
		public int? Track1Offset, Track2Offset;  // 0-based position (0 = first digit) of the 3-digit CVV in each track's discretionary data
		public List<string> OfflineTests = new(); // offline cryptography tests (OfflineTests.All ids); when any is ticked the run is these tests
		public string Cvk = "";                   // CVK typed for the CVV / CVC tests (empty: the key profile's)
		public int? ChipCvvOffset;                // iCVV offset in the chip's track 2 discretionary data
		public string Pvk = "", PvvPin = "", Cvv2 = "";   // PVV tests: PVK and the card's PIN; CVV2 test: the printed value

		public void ApplyTo(LiveTransactionOptions keys)
		{
			if (!Oda) keys.Oda = OdaChoice.None;
			keys.OfflinePin = OfflinePin ? (Pin.Length > 0 ? Pin : keys.OfflinePin) : "";
			keys.AskPin = OfflinePin || !OfflinePinOffered;   // unticked on purpose: no PIN; not offered: ask if the card wants one after all
			keys.IssuerAuthentication = IssuerAuthentication;
			keys.SecondGenerateAc = SecondGenerateAc;
			keys.ScriptMacOrder = LegacyScriptMac ? EmvCrypto.ScriptMacOrder.Legacy : EmvCrypto.ScriptMacOrder.Emv;
			if (!Script) keys.Script = ScriptChoice.None;
			else if (keys.Script == ScriptChoice.None && ScriptOverride is { } so) keys.Script = so;
			if (Cvk.Length > 0) keys.Cvk = Cvk;
			if (ChipCvvOffset != null) keys.ChipCvvOffset = ChipCvvOffset;
			if (Pvk.Length > 0) keys.Pvk = Pvk;
			keys.PvvPin = PvvPin; keys.Cvv2 = Cvv2;
			keys.Magstripe = Magstripe || OfflineTests.Contains("CVV-MAG") || OfflineTests.Contains("PVV-MAG") ? new MagstripeInput { Track1 = Track1.Trim(), Track2 = Track2.Trim(), Track1Offset = Track1Offset, Track2Offset = Track2Offset } : null;
		}
	}

	// What the card itself says about the run: whether its CVM list asks for
	// an offline PIN, and whether its state calls for an issuer script.
	public sealed class PlanFacts
	{
		public bool OfflinePinRequired;
		public string CvmText = "";
		public int? PinTryCounter;
		public bool ApplicationBlocked;
		public ScriptChoice? NeededScript;
		public string ScriptReason = "";

		public static PlanFacts From(CardReadResult? r)
		{
			var f = new PlanFacts();
			if (r == null) return f;
			string? cvm = r.Image?.First("8E");
			if (cvm != null && cvm.Length >= 20)
			{
				var methods = new List<string>();
				for (int i = 16; i + 4 <= cvm.Length; i += 4)
				{
					int code = Convert.ToInt32(cvm.Substring(i, 2), 16) & 0x3F;
					if (code is 0x01 or 0x03 or 0x04 or 0x05) f.OfflinePinRequired = true;
					methods.Add(code switch { 0x00 => "fail", 0x01 => "plaintext PIN", 0x02 => "online PIN", 0x03 => "plaintext PIN + signature", 0x04 => "enciphered PIN", 0x05 => "enciphered PIN + signature", 0x1E => "signature", 0x1F => "no CVM", _ => code.ToString("X2") });
				}
				f.CvmText = "CVM list: " + string.Join(", ", methods.Distinct());
			}
			else f.CvmText = "no CVM list on the card";
			if (r.Data.TryGetValue("9F17", out var ptc) && ptc.Length == 2) f.PinTryCounter = Convert.ToInt32(ptc, 16);
			f.ApplicationBlocked = r.Trace.Any(l => l.Contains(" 6283")) || r.Warnings.Any(w => w.Contains("6283"));
			if (f.ApplicationBlocked) { f.NeededScript = ScriptChoice.ApplicationUnblock; f.ScriptReason = "the application is blocked (SELECT returned 6283): APPLICATION UNBLOCK"; }
			else if (f.PinTryCounter == 0) { f.NeededScript = ScriptChoice.PinUnblock; f.ScriptReason = "the PIN try counter is 0: PIN UNBLOCK"; }
			return f;
		}
	}

	// The selection box shown by Run Transaction in place of the old warning:
	// one line per part of the transaction, the PIN asked for only when the
	// card's CVM list wants one, the script offered only when the card needs
	// one or one was chosen, and the stripe fields when the magnetic-stripe
	// cases are ticked. Fixed size: the buttons never move.
	public sealed class TransactionPlanForm : Form
	{
		public TransactionPlan Plan { get; } = new();
		private readonly CheckBox _oda, _pin, _firstAc, _issuerAuth, _secondAc, _script, _mag, _legacyMac;
		private readonly TextBox _pinBox, _track1, _track2, _offset1, _offset2;
		private readonly Control _magBlock;
		private readonly bool _scriptChosen, _pinAsked, _scriptOffered;

		public TransactionPlanForm(string reader, LiveTransactionOptions keys, string odaText, string scriptText, PlanFacts facts, bool imkPresent = true)
		{
			Text = "Run Transaction";
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(640, 960);
			BackColor = UiKit.Canvas;
			Font = UiFonts.Body;
			Theme.ApplyChrome(this);

			var card = UiKit.Card();
			card.Padding = new Padding(22, 16, 22, 14);
			var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, BackColor = Color.Transparent };
			stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

			var planCaption = UiKit.SectionCaption("Transactions to run");
			planCaption.AutoSize = true;
			planCaption.Margin = new Padding(0, 0, 0, 2);
			stack.Controls.Add(planCaption);
			var planHint = UiKit.Hint($"Card in {reader}. Untick what this run should leave out.");
			planHint.Margin = new Padding(0, 0, 0, Theme.S.Md);
			planHint.MaximumSize = new Size(580, 0);
			stack.Controls.Add(planHint);

			bool odaChosen = keys.Oda != OdaChoice.None;
			_scriptChosen = keys.Script != ScriptChoice.None;
			_oda = Tick($"Offline data authentication (certificates, DDA, CDA): {odaText}", odaChosen, true);
			_firstAc = Tick(imkPresent ? "First GENERATE AC and cryptogram validation (untick for offline data authentication only)" : "First GENERATE AC and cryptogram validation (IMK-AC not entered: offline data authentication only)", imkPresent, imkPresent);
			_issuerAuth = Tick("Issuer authentication: ARPC " + (keys.Arpc == ArpcChoice.Method2 ? "method 2, CSU " + keys.Csu : keys.Arpc == ArpcChoice.Method1 ? "method 1, ARC " + keys.Arc : "method by the card's CVN"), true, true);
			_secondAc = Tick("Second GENERATE AC (TC after issuer authentication)", true, true);

			// PIN: only when the CVM list asks for an offline PIN.
			_pin = Tick("Cardholder verification with offline PIN (the CVM list requires it)", facts.OfflinePinRequired, facts.OfflinePinRequired);
			_pinBox = UiKit.Field("PIN", 12);
			_pinBox.Text = keys.OfflinePin; _pinBox.PasswordChar = '•'; _pinBox.Width = 120;
			var pinShell = UiKit.InputShell(_pinBox); pinShell.Width = 140; pinShell.Margin = new Padding(26, 0, 0, 8);
			var pinRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent, Margin = new Padding(0), WrapContents = false };
			pinRow.Controls.Add(pinShell);
			pinRow.Controls.Add(new Label { Text = facts.PinTryCounter is { } ptc ? $"PIN try counter {ptc}" : facts.CvmText, AutoSize = true, ForeColor = UiKit.TextSecondary, Margin = new Padding(10, 6, 0, 0) });
			_pinAsked = facts.OfflinePinRequired;
			_pin.Visible = pinRow.Visible = _pinAsked;
			_pin.CheckedChanged += (s, e) => pinRow.Enabled = _pin.Checked;

			// Script: when the card's state calls for one, or one was chosen on the tab.
			bool scriptNeeded = facts.NeededScript != null;
			_script = Tick(scriptNeeded ? $"Issuer script: {facts.ScriptReason}" : $"Issuer script: {scriptText}", scriptNeeded || _scriptChosen, true);
			_scriptOffered = scriptNeeded || _scriptChosen;
			_script.Visible = _scriptOffered;
			if (scriptNeeded && !_scriptChosen) Plan.ScriptOverride = facts.NeededScript;
			_legacyMac = Tick("Script MAC in the legacy order (ATC, ARQC, header) instead of the EMV order (header, ATC, ARQC)", keys.ScriptMacOrder == EmvCrypto.ScriptMacOrder.Legacy, true);
			_legacyMac.Margin = new Padding(26, 0, 0, 6);
			_legacyMac.Visible = _scriptOffered;

			_mag = Tick("Magnetic stripe test cases (compare the stripe with the chip)", false, true);
			foreach (var c in new Control[] { _oda, _pin, pinRow, _firstAc, _issuerAuth, _secondAc, _script, _legacyMac, _mag }) stack.Controls.Add(c);

			// Offline cryptography tests: when any is ticked, the run is these tests, each with its own verdict.
			var cryptoCaption = UiKit.SectionCaption("Offline cryptography tests");
			cryptoCaption.AutoSize = true;
			cryptoCaption.Margin = new Padding(0, Theme.S.Md, 0, 0);
			stack.Controls.Add(cryptoCaption);
			stack.Controls.Add(UiKit.Hint("Run after the transaction, each with its own verdict."));
			var testRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, BackColor = Color.Transparent, MaximumSize = new Size(590, 0), Margin = new Padding(0, 0, 0, 6) };
			foreach (var (id, name, description) in OfflineTests.All)
			{
				var cb = new CheckBox { Text = name, Tag = id, AutoSize = true, Margin = new Padding(0, 0, Theme.S.Lg, Theme.S.Xs), Font = UiFonts.Body, ForeColor = UiKit.TextPrimary, BackColor = Color.Transparent };
				_tips.SetToolTip(cb, description);
				_testBoxes.Add(cb);
				testRow.Controls.Add(cb);
			}
			stack.Controls.Add(testRow);

			// Card verification value tests: CVK from the key profile, editable here.
			var cvvCaption = UiKit.SectionCaption("CVV / PVV tests");
			cvvCaption.AutoSize = true;
			cvvCaption.Margin = new Padding(0, Theme.S.Sm, 0, 0);
			stack.Controls.Add(cvvCaption);
			stack.Controls.Add(UiKit.Hint("Run after the transaction, each with its own verdict."));
			var cvvRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, BackColor = Color.Transparent, MaximumSize = new Size(590, 0), Margin = new Padding(0, 0, 0, 4) };
			foreach (var (id, name, description) in CvvTests.All)
			{
				var cb = new CheckBox { Text = name, Tag = id, AutoSize = true, Margin = new Padding(0, 0, Theme.S.Lg, Theme.S.Xs), Font = UiFonts.Body, ForeColor = UiKit.TextPrimary, BackColor = Color.Transparent };
				_tips.SetToolTip(cb, description);
				_cvvBoxes.Add(cb);
				cvvRow.Controls.Add(cb);
			}
			stack.Controls.Add(cvvRow);
			_cvk = UiKit.Field("32 hex (from the issuer key profile)", 32);
			_cvk.Text = keys.Cvk;
			_chipOffset = UiKit.Field("1 = first digit after service code", 2);
			_chipOffset.Text = keys.ChipCvvOffset?.ToString() ?? "";
			var cvvKeys = UiKit.TwoColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("CVK"), UiKit.InputShell(_cvk), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("Chip iCVV offset (optional, from 0)"), UiKit.InputShell(_chipOffset), "0 = the first discretionary digit after tag 57's service code."));
			cvvKeys.Margin = new Padding(26, 0, 0, 0);
			cvvKeys.Visible = false;
			stack.Controls.Add(cvvKeys);
			_pvk = UiKit.Field("32 hex (from the issuer key profile)", 32);
			_pvk.Text = keys.Pvk;
			_pvvPin = UiKit.Field("the card's PIN (not saved, not reported)", 12);
			_pvvPin.PasswordChar = '•';
			_pvvPin.Text = keys.OfflinePin;
			var pvvKeys = UiKit.TwoColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("PVK"), UiKit.InputShell(_pvk), ""),
				UiKit.FieldBlock(UiKit.FieldLabel("PIN (for the PVV)"), UiKit.InputShell(_pvvPin), ""));
			pvvKeys.Margin = new Padding(26, 0, 0, 0);
			pvvKeys.Visible = false;
			stack.Controls.Add(pvvKeys);
			_cvv2 = UiKit.Field("3 digits printed on the back", 3);
			var cvv2Row = UiKit.TwoColumns(UiKit.FieldBlock(UiKit.FieldLabel("CVV2 / CVC2 printed on the card"), UiKit.InputShell(_cvv2), ""), new Panel { Height = 1, BackColor = Color.Transparent });
			cvv2Row.Margin = new Padding(26, 0, 0, 0);
			cvv2Row.Visible = false;
			stack.Controls.Add(cvv2Row);

			// Stripe data, shown only when the magnetic-stripe cases are ticked.
			_track1 = UiKit.Field("B4761340000000019^TEST/CARD^30122010000000000   (sentinels optional)", 90);
			_track2 = UiKit.Field("4761340000000019=30122010000000000   (sentinels optional)", 45);
			_offset1 = UiKit.Field("1 = first discretionary digit", 2);
			_offset2 = UiKit.Field("1 = first digit after service code", 2);
			var mag = UiKit.SubStack();
			mag.Margin = new Padding(26, 0, 0, 0);
			mag.Controls.Add(UiKit.FieldBlock(UiKit.FieldLabel("Track 1 (as read from the stripe)"), UiKit.InputShell(_track1), ""));
			mag.Controls.Add(UiKit.FieldBlock(UiKit.FieldLabel("Track 2 (as read from the stripe)"), UiKit.InputShell(_track2), ""));
			mag.Controls.Add(UiKit.TwoColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("Stripe CVV offset — track 1 (optional, from 0)"), UiKit.InputShell(_offset1), "0 = the first character of track 1 discretionary data."),
				UiKit.FieldBlock(UiKit.FieldLabel("Stripe CVV offset — track 2 (optional, from 0)"), UiKit.InputShell(_offset2), "0 = the first discretionary digit after YYMM and the 3-digit service code.")));
			mag.Visible = false;
			_magBlock = mag;
			stack.Controls.Add(mag);
			void Show()
			{
				mag.Visible = _mag.Checked || CvvTicked("CVV-MAG") || CvvTicked("PVV-MAG");
				cvvKeys.Visible = _cvvBoxes.Any(b => b.Checked && CvvTests.NeedsCvk((string)b.Tag!));
				pvvKeys.Visible = _cvvBoxes.Any(b => b.Checked && CvvTests.NeedsPvk((string)b.Tag!));
				cvv2Row.Visible = CvvTicked("CVV2");
			}
			_mag.CheckedChanged += (s, e) => Show();
			foreach (var b in _cvvBoxes) b.CheckedChanged += (s, e) => Show();
			_secondAc.CheckedChanged += (s, e) => { if (!_secondAc.Checked) { _issuerAuth.Checked = false; _script.Checked = false; } _issuerAuth.Enabled = _secondAc.Checked && _firstAc.Checked; _script.Enabled = _secondAc.Checked && _firstAc.Checked; };
			_firstAc.CheckedChanged += (s, e) =>
			{
				bool on = _firstAc.Checked;
				if (!on) { _secondAc.Checked = false; _pin.Checked = false; }
				_secondAc.Enabled = on; _pin.Enabled = on && _pinAsked; pinRow.Enabled = on && _pin.Checked;
				if (!on) _oda.Checked = true;
			};
			if (!imkPresent) { _secondAc.Checked = false; _secondAc.Enabled = false; _pin.Checked = false; _pin.Enabled = false; }

			var note = new Label
			{
				Dock = DockStyle.Bottom, Height = 36, AutoSize = false, ForeColor = UiKit.TextSecondary, Font = UiFonts.Micro,
				Text = "Every GENERATE AC moves the card's ATC on; an issuer script changes the card's counters. Nothing else is written.", TextAlign = ContentAlignment.MiddleLeft
			};
			var run = UiKit.PrimaryButton("Run", 128, Glyph.Play, "Run the selected transaction and tests");
			run.Click += (s, e) => { if (Collect()) { DialogResult = DialogResult.OK; Close(); } };
			var cancel = UiKit.GhostButton("Cancel", 108, Glyph.Close, "Cancel without running");
			cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
			var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, BackColor = Color.Transparent, Padding = new Padding(0, 8, 0, 0) };
			buttons.Controls.Add(run); buttons.Controls.Add(cancel);
			card.Controls.Add(stack);
			card.Controls.Add(note);
			card.Controls.Add(buttons);
			stack.BringToFront();
			var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = UiKit.Canvas };
			outer.Controls.Add(card);
			Controls.Add(outer);
			AcceptButton = run; CancelButton = cancel;
		}

		private static CheckBox Tick(string text, bool on, bool enabled) => new CheckBox
		{
			Text = text, Checked = on, Enabled = enabled, AutoSize = true, Margin = new Padding(0, 0, 0, 6),
			Font = UiFonts.Body, ForeColor = UiKit.TextPrimary, BackColor = Color.Transparent, MaximumSize = new Size(580, 0)
		};

		private readonly List<CheckBox> _testBoxes = new(), _cvvBoxes = new();
		private readonly TextBox _cvk, _chipOffset, _pvk, _pvvPin, _cvv2;
		private bool CvvTicked(string id) => _cvvBoxes.Any(b => b.Checked && (string)b.Tag! == id);
		public IReadOnlyList<string> CvvTestNames => _cvvBoxes.Select(b => b.Text).ToList();
		private readonly ToolTip _tips = new() { AutoPopDelay = 15000 };
		public IReadOnlyList<string> OfflineTestNames => _testBoxes.Select(b => b.Text).ToList();
		public bool PinAsked => _pinAsked;
		public bool ScriptOffered => _scriptOffered;

		// Tests and the harness set the plan without the dialog.
		public void Set(TransactionPlan p)
		{
			_firstAc.Checked = p.Transaction && _firstAc.Enabled;
			_oda.Checked = p.Oda && _oda.Enabled; _pin.Checked = p.OfflinePin && _pinAsked; _pinBox.Text = p.Pin.Length > 0 ? p.Pin : _pinBox.Text;
			_issuerAuth.Checked = p.IssuerAuthentication; _secondAc.Checked = p.SecondGenerateAc; _script.Checked = p.Script && _scriptOffered; _legacyMac.Checked = p.LegacyScriptMac;
			_mag.Checked = p.Magstripe; _track1.Text = p.Track1; _track2.Text = p.Track2; _offset1.Text = p.Track1Offset?.ToString() ?? ""; _offset2.Text = p.Track2Offset?.ToString() ?? "";
			foreach (var b in _testBoxes.Concat(_cvvBoxes)) b.Checked = p.OfflineTests.Contains((string)b.Tag!);
			if (p.Cvk.Length > 0) _cvk.Text = p.Cvk;
			if (p.ChipCvvOffset != null) _chipOffset.Text = p.ChipCvvOffset.ToString();
			if (p.Pvk.Length > 0) _pvk.Text = p.Pvk;
			if (p.PvvPin.Length > 0) _pvvPin.Text = p.PvvPin;
			if (p.Cvv2.Length > 0) _cvv2.Text = p.Cvv2;
		}

		public string Problem { get; private set; } = "";
		public bool Collect()
		{
			if (Validate()) return true;
			AlertForm.Show(this, "Run Transaction", Problem, null, AlertKind.Warning);
			return false;
		}

		// Reads the boxes into the plan; Problem says what is missing (no dialog).
		public bool Validate()
		{
			Plan.Transaction = _firstAc.Checked;
			Plan.Oda = _oda.Checked; Plan.OfflinePin = _pinAsked && _pin.Checked; Plan.Pin = new string(_pinBox.Text.Where(char.IsDigit).ToArray());
			Plan.IssuerAuthentication = _issuerAuth.Checked; Plan.SecondGenerateAc = _secondAc.Checked; Plan.Script = _scriptOffered && _script.Checked;
			Plan.LegacyScriptMac = _legacyMac.Checked;
			Plan.Magstripe = _mag.Checked; Plan.Track1 = _track1.Text.Trim(); Plan.Track2 = _track2.Text.Trim();
			Plan.OfflineTests = _testBoxes.Concat(_cvvBoxes).Where(b => b.Checked).Select(b => (string)b.Tag!).ToList();
			bool cvv = _cvvBoxes.Any(b => b.Checked && CvvTests.NeedsCvk((string)b.Tag!));
			bool pvv = _cvvBoxes.Any(b => b.Checked && CvvTests.NeedsPvk((string)b.Tag!));
			Plan.Cvk = cvv ? new string(_cvk.Text.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant() : "";
			Plan.ChipCvvOffset = cvv ? Offset(_chipOffset.Text) : null;
			Plan.Pvk = pvv ? new string(_pvk.Text.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant() : "";
			Plan.PvvPin = pvv ? new string(_pvvPin.Text.Where(char.IsDigit).ToArray()) : "";
			Plan.Cvv2 = CvvTicked("CVV2") ? new string(_cvv2.Text.Where(char.IsDigit).ToArray()) : "";
			Plan.Track1Offset = Offset(_offset1.Text); Plan.Track2Offset = Offset(_offset2.Text);
			Problem = "";
			// An empty PIN is asked for when the card needs it during the transaction.
			if (Plan.OfflinePin && Plan.Pin.Length > 0 && Plan.Pin.Length is < 4 or > 12) Problem = "The offline PIN is 4 to 12 digits; leave it empty to be asked during the transaction, or untick cardholder verification.";
			Plan.OfflinePinOffered = _pinAsked;
			if (cvv && Plan.Cvk.Length != 32) Problem = "Type the CVK (32 hex characters) for the CVV / CVC tests, or add it to the issuer key profile.";
			if (cvv && _chipOffset.Text.Trim().Length > 0 && Plan.ChipCvvOffset == null) Problem = "The iCVV offset must be 0 or more (0 = first digit of the discretionary data).";
			if (CvvTicked("CVV-MAG") && Plan.Track2.Length == 0) Problem = "Type track 2 as read from the magnetic stripe for the magstripe CVV test.";
			if (CvvTicked("PVV-MAG") && Plan.Track2.Length == 0) Problem = "Type track 2 as read from the magnetic stripe for the magstripe PVV test.";
			if (pvv && Plan.Pvk.Length != 32) Problem = "Type the PVK (32 hex characters) for the PVV tests, or add it to the issuer key profile.";
			if (pvv && Plan.PvvPin.Length is < 4 or > 12) Problem = "Type the card's PIN (4 to 12 digits) for the PVV tests.";
			if (CvvTicked("CVV2") && Plan.Cvv2.Length != 3) Problem = "Type the 3-digit CVV2 / CVC2 printed on the back of the card.";
			if (Plan.Magstripe && Plan.Track2.Length == 0) Problem = "Type track 2 as read from the magnetic stripe (track 1 and the offsets are optional).";
			if ((Plan.Magstripe || CvvTicked("CVV-MAG") || CvvTicked("PVV-MAG")) && (_offset1.Text.Trim().Length > 0 && Plan.Track1Offset == null || _offset2.Text.Trim().Length > 0 && Plan.Track2Offset == null)) Problem = "A CVV offset must be 0 or more (0 = first digit of that track's discretionary data).";
			return Problem.Length == 0;
		}

		private static int? Offset(string s) => int.TryParse(s.Trim(), out int off) && off >= 0 ? off : null;
	}
}
