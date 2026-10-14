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
		private Button btnRefresh, btnRead, btnClear, btnToParser, btnReport, btnTransaction, btnXemv;
		private Control interfaceBar = null!;
		private TextBox txtAmount, txtCountry, txtCurrency, txtImkAc, txtImkSmi, txtImkSmc, txtCsu, txtTerminal, txtPin;
		private Label lblReader, lblAid, lblAmount, lblCountry, lblCurrency, lblStatus, lblImkAc, lblImkSmi, lblImkSmc, lblArpc, lblScript, lblCsu, lblTerminal, lblPin, lblFirstAc;
		private LinkLabel lblSavedPath;
		private RichTextBox txtTrace;
		private ListView lvStages;
		private Label lblVerdict;
		private ListView lvChecks;
		private Action<int> selectResultsView = _ => { };
		private CardFacePanel cardFace;
		private Action<int> selectInterface;
		private int _interfaceIndex;

		private void InitializeComponent()
		{
			components = new System.ComponentModel.Container();
			this.BackColor = UiKit.Canvas;
			this.Font = new Font("Segoe UI", 9.75f);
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
			split.Panel1.BackColor = UiKit.Canvas;
			split.Panel2.BackColor = UiKit.Canvas;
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
			btnRefresh = UiKit.GhostButton("Refresh", 100);
			lblReader = UiKit.FieldLabel("Reader");
			var pick = new TableLayoutPanel { Dock = DockStyle.Top, Height = UiKit.ControlHeight, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent, Margin = new Padding(0) };
			pick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			pick.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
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

			// One row of actions
			btnRead = UiKit.PrimaryButton("Read Card", 110);
			btnTransaction = UiKit.PrimaryButton("Run Transaction", 150);
			btnClear = UiKit.GhostButton("Clear", 72, UiKit.Danger);
			btnToParser = UiKit.GhostButton("To Parser", 100);
			btnReport = UiKit.GhostButton("Report", 92);
			btnXemv = UiKit.GhostButton("XEMV", 76);
			btnClear.Width = 66; btnToParser.Width = 96; btnRead.Width = 106; btnTransaction.Width = 144; btnReport.Width = 84;
			btnToParser.Enabled = btnReport.Enabled = btnXemv.Enabled = false;
			UiKit.AddRow(stack, UiKit.ButtonRow(btnRead, btnTransaction, btnClear, btnToParser, btnXemv, btnReport));

			UiKit.AddRow(stack, UiKit.Divider());

			// Bottom: the card face on the left, terminal data and status on the
			// right, so the whole pane fits a normal window without scrolling.
			cardFace = new CardFacePanel();
			cardFace.Size = new Size(300, 189);
			txtTerminal = UiKit.Field("tag=value per line, e.g. 9F33=20E0C8", maxLength: int.MaxValue);
			txtTerminal.Multiline = true; txtTerminal.WordWrap = false; txtTerminal.AcceptsReturn = true;
			txtTerminal.ScrollBars = ScrollBars.Vertical;
			txtTerminal.Font = new Font("Consolas", 9f);
			txtTerminal.Text = DefaultTerminalData;
			lblTerminal = UiKit.FieldLabel("Terminal data (tag=value per line)");
			lblStatus = new Label
			{
				AutoSize = true, Font = new Font("Segoe UI", 9f), ForeColor = UiKit.TextSecondary,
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
			Text = text, AutoSize = true, Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
			ForeColor = UiKit.LabelCaption, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 8)
		};

		// A key box narrow enough for three across: monospace, slightly smaller.
		private static TextBox KeyField()
		{
			var t = UiKit.Field("32 or 48 hex", maxLength: 48);
			t.Font = new Font("Consolas", 8.5f);
			return t;
		}

		// ── RIGHT: APDU trace above, parsed card data below ─────────────
		private Control BuildOutputCards()
		{
			// Results on top: a verdict banner and one row per stage, coloured.
			// The APDU trace takes the rest; the parsed records live on the Parser
			// tab, one click away with "To Parser".
			var traceCard = UiKit.OutputCard("APDU TRACE", out txtTrace);
			txtTrace.Font = new Font("Consolas", 9.5f);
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
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));   // banner
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));   // view switch
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // stage list / validation checks

			layout.Controls.Add(new Label
			{
				Text = "RESULTS", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = UiKit.LabelCaption, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent
			}, 0, 0);

			lblVerdict = new Label
			{
				Dock = DockStyle.Fill, Text = "No card read yet", TextAlign = ContentAlignment.MiddleLeft,
				Font = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold), ForeColor = UiKit.TextSecondary,
				BackColor = UiKit.DisabledBg, Padding = new Padding(12, 0, 12, 0), Margin = new Padding(0, 0, 0, 8)
			};
			layout.Controls.Add(lblVerdict, 0, 1);

			// Transaction flow (the stages) or the validation checks a PVT run makes.
			var views = UiKit.Segmented(new[] { "Transaction flow", "Validation checks" }, ShowResultsView, out selectResultsView);
			views.Margin = new Padding(0, 0, 0, 6);
			layout.Controls.Add(views, 0, 2);

			lvStages = new ListView
			{
				Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false,
				MultiSelect = false, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9.5f),
				BackColor = Color.White, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true, OwnerDraw = true
			};
			lvStages.Columns.Add("Stage", 250);
			lvStages.Columns.Add("Status", 96);
			lvStages.Columns.Add("Result", 900);
			lvStages.Resize += (s, e) => { try { lvStages.Columns[2].Width = Math.Max(200, lvStages.ClientSize.Width - lvStages.Columns[0].Width - lvStages.Columns[1].Width - 4); } catch { } };
			lvChecks = new ListView
			{
				Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, Visible = false,
				MultiSelect = false, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9.5f),
				BackColor = Color.White, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true, OwnerDraw = true
			};
			lvChecks.Columns.Add("Check", 230);
			lvChecks.Columns.Add("Group", 150);
			lvChecks.Columns.Add("Status", 96);
			lvChecks.Columns.Add("Result", 900);
			lvChecks.Resize += (s, e) => { try { lvChecks.Columns[3].Width = Math.Max(200, lvChecks.ClientSize.Width - lvChecks.Columns[0].Width - lvChecks.Columns[1].Width - lvChecks.Columns[2].Width - 4); } catch { } };
			StyleStageList();
			var listWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1), Margin = new Padding(0) };
			listWrap.Paint += (s, e) => { using var p = new Pen(UiKit.BorderInput, 1); e.Graphics.DrawRectangle(p, 0, 0, listWrap.Width - 1, listWrap.Height - 1); };
			listWrap.Controls.Add(lvStages);
			listWrap.Controls.Add(lvChecks);
			layout.Controls.Add(listWrap, 0, 3);

			// The full result of the selected row, since a row can only show one line.
			layout.RowCount = 5;
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));   // room for a check's findings, one per line
			lblStageDetail = new Label
			{
				Dock = DockStyle.Fill, AutoSize = false, Font = new Font("Segoe UI", 9.25f), ForeColor = UiKit.TextPrimary,
				BackColor = Color.Transparent, TextAlign = ContentAlignment.TopLeft, Padding = new Padding(2, 6, 2, 0),
				Text = "Select a stage to read its full result; the APDU trace jumps to it."
			};
			layout.Controls.Add(lblStageDetail, 0, 4);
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
