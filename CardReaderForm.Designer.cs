using System;
using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	partial class CardReaderForm
	{
		private System.ComponentModel.IContainer components = null;
		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null)) components.Dispose();
			base.Dispose(disposing);
		}

		public const string AutoAid = "Auto (first application listed)";
		// The terminal profile MI Tool++ sends, so runs on the same card compare line for line.
		// Lines other than tag=value: FLOOR (floor limit), TAC_DENIAL / TAC_ONLINE /
		// TAC_DEFAULT (terminal action codes). 95 and 9F34 are not listed: the
		// terminal stages compute them; add a line to force a value.
		public const string DefaultTerminalData = "9F40=8365F200F0\r\nDF3A=0040000000\r\n9F33=20E0C8\r\n9F09=0002\r\n9F15=0000\r\n9F35=22\r\n9F1C=0000000000000000\r\nDF16=0000\r\nFLOOR=000000000000\r\nTAC_DENIAL=0010000000\r\nTAC_ONLINE=DC4004F800\r\nTAC_DEFAULT=DC4000A800";
		private ComboBox cboReader, cboAid, cboArpc, cboScript, cboFirstAc, cboOda, cboKeyProfile;
		private Label lblOda, lblStageDetail;
		private Button btnRefresh, btnRead, btnClear, btnReport, btnTransaction, btnXemv;
		private Control interfaceBar = null!;
		private TextBox txtAmount, txtCountry, txtCurrency, txtImkAc, txtImkSmi, txtImkSmc, txtCsu, txtTerminal, txtPin;
		private Label lblReader, lblAid, lblAmount, lblCountry, lblCurrency, lblStatus, lblImkAc, lblImkSmi, lblImkSmc, lblArpc, lblScript, lblCsu, lblTerminal, lblPin, lblFirstAc;
		private LinkLabel lblSavedPath;
		private RichTextBox txtTrace;
		private ListView lvStages;
		private UiKit.Banner verdictBanner;
		private ListView lvChecks;
		private Control stageResultsWell = null!, checkResultsWell = null!;
		private Action<int> selectResultsView = _ => { };
		private CardFacePanel cardFace;
		private Action<int> selectInterface;
		private int _interfaceIndex;

		private void InitializeComponent()
		{
			components = new System.ComponentModel.Container();
			this.BackColor = UiKit.Canvas;
			this.Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);
			this.AutoScaleMode = AutoScaleMode.Dpi;
			this.Dock = DockStyle.Fill;

			var split = new SplitContainer
			{
				Dock = DockStyle.Fill,
				Orientation = Orientation.Vertical,
				BackColor = UiKit.Canvas,
				SplitterWidth = 8,
				BorderStyle = BorderStyle.None
			};
			UiKit.ThemedSplit(split);
			split.Panel1.Padding = new Padding(0, 0, 4, 0);
			split.Panel2.Padding = new Padding(4, 0, 0, 0);
			split.Panel1.Controls.Add(BuildInputCard());
			split.Panel2.Controls.Add(BuildOutputCards());
			this.Controls.Add(split);

			this.Load += (s, e) =>
			{
				try
				{
					split.Panel1MinSize = 380;
					split.Panel2MinSize = 460;
					split.SplitterDistance = (int)(split.Width * 0.40);
				}
				catch { }
			};
		}

		// ── LEFT: reader, terminal profile, actions, card face ──────────
		private Control BuildInputCard()
		{
			var card = UiKit.Card();
			var stack = UiKit.FormStack(card);

			UiKit.AddRow(stack, Caption("CARD READER"));

			// Reader + Refresh
			cboReader = UiKit.Dropdown();
			btnRefresh = UiKit.IconButton(Glyph.Refresh, "Refresh connected smart-card readers", _tipsButtons);
			lblReader = UiKit.FieldLabel("Reader");
			var pick = new TableLayoutPanel { Dock = DockStyle.Top, Height = UiKit.ControlHeight, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent, Margin = new Padding(0) };
			pick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			pick.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, btnRefresh.Width + Theme.S.Sm));
			var shell = UiKit.ComboShell(cboReader); shell.Dock = DockStyle.Fill; shell.Margin = new Padding(0, 0, 8, 0);
			btnRefresh.Dock = DockStyle.Fill; btnRefresh.Margin = new Padding(0);
			pick.Controls.Add(shell, 0, 0);
			pick.Controls.Add(btnRefresh, 1, 0);

			// Application | Interface
			cboAid = UiKit.Dropdown();
			cboAid.Items.Add(AutoAid);
			cboAid.SelectedIndex = 0;
			lblAid = UiKit.FieldLabel("Application");
			var seg = UiKit.Segmented(new[] { "Auto", "Contact", "Contactless" }, i => _interfaceIndex = i, out selectInterface);
			seg.Margin = new Padding(0);
			interfaceBar = seg;
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(lblReader, pick, null),
				UiKit.FieldBlock(UiKit.FieldLabel("Interface"), seg, null), leftPercent: 62f));
			UiKit.AddRow(stack, UiKit.FieldBlock(lblAid, UiKit.ComboShell(cboAid), null));

			// Amount | Country | Currency
			txtAmount = UiKit.Field("000000000100", maxLength: 12);
			txtCountry = UiKit.Field("0784", maxLength: 4);
			txtCurrency = UiKit.Field("0784", maxLength: 4);
			txtAmount.Text = "000000000100"; txtCountry.Text = "0784"; txtCurrency.Text = "0784";
			lblAmount = UiKit.FieldLabel("Amount (9F02)");
			lblCountry = UiKit.FieldLabel("Country (9F1A)");
			lblCurrency = UiKit.FieldLabel("Currency (5F2A)");
			UiKit.AddRow(stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(lblAmount, UiKit.InputShell(txtAmount), null),
				UiKit.FieldBlock(lblCountry, UiKit.InputShell(txtCountry), null),
				UiKit.FieldBlock(lblCurrency, UiKit.InputShell(txtCurrency), null)));

			UiKit.AddRow(stack, UiKit.Divider());
			// Caption with the key profile picker beside it (Screens > Issuer Keys keeps the profiles).
			cboKeyProfile = UiKit.Dropdown();
			var keysHead = new TableLayoutPanel { Dock = DockStyle.Top, Height = 40, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent, Margin = new Padding(0, 2, 0, 4) };
			keysHead.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
			keysHead.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			keysHead.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			var keysCaption = Caption("ISSUER KEYS");
			keysCaption.AutoSize = false; keysCaption.Dock = DockStyle.Fill; keysCaption.TextAlign = ContentAlignment.MiddleLeft; keysCaption.Margin = new Padding(0);
			var profileShell = UiKit.ComboShell(cboKeyProfile);
			profileShell.Dock = DockStyle.Fill;
			keysHead.Controls.Add(keysCaption, 0, 0);
			keysHead.Controls.Add(profileShell, 1, 0);
			UiKit.AddRow(stack, keysHead);

			// IMK-AC | IMK-SMI | IMK-SMC
			txtImkAc = KeyField(); txtImkSmi = KeyField(); txtImkSmc = KeyField();
			txtImkAc.Text = txtImkSmi.Text = txtImkSmc.Text = CertificationForm.DefaultImk;
			lblImkAc = UiKit.FieldLabel("IMK-AC");
			lblImkSmi = UiKit.FieldLabel("IMK-SMI");
			lblImkSmc = UiKit.FieldLabel("IMK-SMC");
			KeyFieldCheck.Attach(txtImkAc, lblImkAc); KeyFieldCheck.Attach(txtImkSmi, lblImkSmi); KeyFieldCheck.Attach(txtImkSmc, lblImkSmc);
			UiKit.AddRow(stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(lblImkAc, UiKit.InputShell(txtImkAc), null),
				UiKit.FieldBlock(lblImkSmi, UiKit.InputShell(txtImkSmi), null),
				UiKit.FieldBlock(lblImkSmc, UiKit.InputShell(txtImkSmc), null)));

			// ARPC | CSU | Script
			cboArpc = UiKit.Dropdown();
			cboArpc.Items.AddRange(new object[] { "Auto (by CVN)", "Method 1 (ARC)", "Method 2 (CSU)" });
			cboArpc.SelectedIndex = 0;
			cboScript = UiKit.Dropdown();
			cboScript.Items.AddRange(new object[] { "No script", "PIN UNBLOCK after final AC (72)", "PIN UNBLOCK before final AC (71)", "APPLICATION UNBLOCK after final AC (72)", "APPLICATION UNBLOCK before final AC (71)" });
			cboScript.SelectedIndex = 0;
			txtCsu = UiKit.Field("08800000", maxLength: 8);
			txtCsu.Text = "08800000";
			lblArpc = UiKit.FieldLabel("ARPC");
			lblCsu = UiKit.FieldLabel("CSU (method 2)");
			lblScript = UiKit.FieldLabel("Issuer script");
			UiKit.AddRow(stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(lblArpc, UiKit.ComboShell(cboArpc), null),
				UiKit.FieldBlock(lblCsu, UiKit.InputShell(txtCsu), null),
				UiKit.FieldBlock(lblScript, UiKit.ComboShell(cboScript), null)));

			// Offline PIN | first GENERATE AC | script timing
			txtPin = UiKit.Field("blank = PIN not entered", maxLength: 12);
			txtPin.PasswordChar = '•';
			cboFirstAc = UiKit.Dropdown();
			cboFirstAc.Items.AddRange(new object[] { "Terminal action analysis", "ARQC (go online)", "TC (approve offline)", "AAC (decline)", "ARQC, then unable to go online" });
			cboFirstAc.SelectedIndex = 0;
			cboOda = UiKit.Dropdown();
			cboOda.Items.AddRange(new object[] { "None", "Auto (what the card offers)", "DDA and CDA", "DDA only", "CDA only" });
			cboOda.SelectedIndex = 1;
			lblPin = UiKit.FieldLabel("Offline PIN");
			lblFirstAc = UiKit.FieldLabel("First GENERATE AC");
			lblOda = UiKit.FieldLabel("Offline data authentication");
			UiKit.AddRow(stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(lblPin, UiKit.InputShell(txtPin), null),
				UiKit.FieldBlock(lblFirstAc, UiKit.ComboShell(cboFirstAc), null),
				UiKit.FieldBlock(lblOda, UiKit.ComboShell(cboOda), null)));

			// Primary operations first; exports and reset have a separate row so labels never clip.
			btnRead = UiKit.PrimaryButton("Read Card", 150, Glyph.Reader, "Read the card without generating an application cryptogram");
			btnTransaction = UiKit.PrimaryButton("Run Transaction", 180, Glyph.Transaction, "Run an EMV transaction and selected tests");
			btnXemv = UiKit.GhostButton("Save XEMV", 140, Glyph.Save, "Save the complete card image as XEMV data");
			btnReport = UiKit.GhostButton("Create Report", 140, Glyph.Report, "Create the card report");
			btnClear = UiKit.GhostButton("Clear Results", 130, Glyph.Clear, "Clear the card result", accent: UiKit.Danger);
			btnReport.Enabled = btnXemv.Enabled = false;
			var actions = UiKit.SubStack();
			actions.Controls.Add(UiKit.ButtonGrid((btnRead, 43f), (btnTransaction, 57f)));
			var secondaryActions = UiKit.ButtonGrid((btnXemv, 34f), (btnReport, 34f), (btnClear, 32f));
			secondaryActions.Margin = new Padding(0, Theme.S.Sm, 0, 0);
			actions.Controls.Add(secondaryActions);
			UiKit.AddRow(stack, actions);

			UiKit.AddRow(stack, UiKit.Divider());

			// Bottom: the card face on the left, terminal data and status on the
			// right, so the whole pane fits a normal window without scrolling.
			cardFace = new CardFacePanel();
			cardFace.Size = new Size(300, 189);
			txtTerminal = UiKit.Field("tag=value per line, e.g. 9F33=20E0C8", maxLength: int.MaxValue);
			txtTerminal.Multiline = true; txtTerminal.WordWrap = false; txtTerminal.AcceptsReturn = true;
			txtTerminal.ScrollBars = ScrollBars.Vertical;
			txtTerminal.Font = UiFonts.Mono;
			txtTerminal.Text = DefaultTerminalData;
			lblTerminal = UiKit.FieldLabel("Terminal data (tag=value per line)");
			lblStatus = new Label
			{
				AutoSize = true, Font = UiFonts.Micro, ForeColor = UiKit.TextSecondary,
				BackColor = Color.Transparent, Margin = new Padding(1, 6, 0, 0), MaximumSize = new Size(330, 0)
			};
			var right = UiKit.SubStack();
			right.Controls.Add(UiKit.FieldBlock(lblTerminal, UiKit.InputShell(txtTerminal, height: 90), null));
			right.Controls.Add(lblStatus);
			lblSavedPath = UiKit.SavedPathLink();
			right.Controls.Add(lblSavedPath);
			var bottom = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent, Margin = new Padding(0) };
			bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 312));
			bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			right.Dock = DockStyle.Fill;
			bottom.Controls.Add(cardFace, 0, 0);
			bottom.Controls.Add(right, 1, 0);
			UiKit.AddRow(stack, bottom);

			return card;
		}

		private static Label Caption(string text) => new Label
		{
			Text = text, AutoSize = true, Font = UiFonts.Caption,
			ForeColor = UiKit.LabelCaption, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 8)
		};

		// A key box narrow enough for three across: monospace, slightly smaller.
		private static TextBox KeyField()
		{
			var t = UiKit.Field("32 or 48 hex", maxLength: 48);
			t.Font = UiFonts.Mono;
			return t;
		}

		// ── RIGHT: APDU trace above, parsed card data below ─────────────
		private Control BuildOutputCards()
		{
			// Results on top: a verdict banner and one row per stage, coloured.
			// The APDU trace takes the rest; XEMV exports the complete card image.
			var traceCard = UiKit.OutputCard("APDU TRACE", out txtTrace);
			txtTrace.Font = UiFonts.Mono;
			AddCopyMenu(txtTrace);
			traceCard.Margin = new Padding(0, 8, 0, 0);

			var column = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = UiKit.Canvas, Margin = new Padding(0) };
			column.RowStyles.Add(new RowStyle(SizeType.Percent, 56));   // the stage list grows with the window; ~15 rows at 1000px
			column.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
			column.Controls.Add(BuildResultsCard(), 0, 0);
			column.Controls.Add(traceCard, 0, 1);
			return column;
		}

		private Control BuildResultsCard()
		{
			var card = UiKit.Card();
			var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Color.Transparent, Padding = new Padding(22, 14, 22, 12) };
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));   // caption
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54 + Theme.S.Md));   // verdict banner
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.H.Default + Theme.S.Sm));   // view switch
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // stage list / validation checks

			layout.Controls.Add(UiKit.SectionCaption("Results"), 0, 0);

			verdictBanner = new UiKit.Banner { Dock = DockStyle.Fill };
			verdictBanner.Set(Theme.Status.Idle, "No card read yet", "Read a card to see the transaction flow and checks.");
			layout.Controls.Add(verdictBanner, 0, 1);

			// Transaction flow (the stages) or the validation checks a PVT run makes.
			var views = UiKit.Segmented(new[] { "Transaction flow", "Validation checks" }, ShowResultsView, out selectResultsView);
			views.Margin = new Padding(0, 0, 0, Theme.S.Sm);
			layout.Controls.Add(views, 0, 2);

			lvStages = new ListView
			{
				Dock = DockStyle.Fill, View = View.Details, HideSelection = false,
				MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true
			};
			lvStages.Columns.Add("Stage", 250);
			lvStages.Columns.Add("Status", 96);
			lvStages.Columns.Add("Result", 900);
			lvStages.Resize += (s, e) => { try { lvStages.Columns[2].Width = Math.Max(200, lvStages.ClientSize.Width - lvStages.Columns[0].Width - lvStages.Columns[1].Width - 4); } catch { } };
			lvChecks = new ListView
			{
				Dock = DockStyle.Fill, View = View.Details, HideSelection = false,
				MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true
			};
			lvChecks.Columns.Add("Check", 230);
			lvChecks.Columns.Add("Group", 150);
			lvChecks.Columns.Add("Status", 96);
			lvChecks.Columns.Add("Result", 900);
			lvChecks.Resize += (s, e) => { try { lvChecks.Columns[3].Width = Math.Max(200, lvChecks.ClientSize.Width - lvChecks.Columns[0].Width - lvChecks.Columns[1].Width - lvChecks.Columns[2].Width - 4); } catch { } };
			StyleStageList();
			var listWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0) };
			stageResultsWell = UiKit.Sunken(lvStages, 1);
			checkResultsWell = UiKit.Sunken(lvChecks, 1);
			checkResultsWell.Visible = false;
			listWrap.Controls.Add(stageResultsWell);
			listWrap.Controls.Add(checkResultsWell);
			stageResultsWell.BringToFront();
			layout.Controls.Add(listWrap, 0, 3);

			// The full result of the selected row, since a row can only show one line.
			layout.RowCount = 5;
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));   // room for a check's findings, one per line
			lblStageDetail = new Label
			{
				Dock = DockStyle.Fill, AutoSize = false, Font = UiFonts.Body, ForeColor = Theme.P.Ink,
				BackColor = Theme.P.SurfaceSunken, TextAlign = ContentAlignment.TopLeft, Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Sm),
				Text = "Select a stage to read its full result; the APDU trace jumps to it."
			};
			var detailWell = UiKit.Sunken(lblStageDetail, 0);
			detailWell.Margin = new Padding(0, Theme.S.Sm, 0, 0);
			UiKit.Themed(lblStageDetail, _ => ApplyDetailTheme());
			layout.Controls.Add(detailWell, 0, 4);
			card.Controls.Add(layout);
			return card;
		}

		// Right-click to copy (the selection, or everything), as on the
		// Certification evidence pane. Ctrl+C on a selection works as well.
		private static void AddCopyMenu(RichTextBox box)
		{
			var menu = new ContextMenuStrip();
			menu.Items.Add("Copy", null, (s, e) => { if (box.TextLength > 0) Clipboard.SetText(box.SelectionLength > 0 ? box.SelectedText : box.Text); });
			menu.Items.Add("Copy all", null, (s, e) => { if (box.TextLength > 0) Clipboard.SetText(box.Text); });
			menu.Items.Add("Select all", null, (s, e) => { box.Focus(); box.SelectAll(); });
			box.ContextMenuStrip = menu;
		}
	}
}
