using System;
using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	partial class Form1
	{
		// ── CONTROLS ─────────────────────────────────────────────────────
		private TextBox txtInput;
		private RichTextBox txtOutput;
		private Button btnParse;
		private Button btnSave;
		private Button btnClear;
		private ToolStripStatusLabel lblStatus;
		private TextBox txtSearch;
		private Button btnSearchNext;
		private Button btnSearchPrev;
		private Button btnSearchClear;
		private Label lblSearchStatus;

		private MenuStrip menuStrip;
		private StatusStrip statusStrip;
		private SplitContainer splitMain;
		private ToolStripStatusLabel lblVersion;
		private ScreenHost tabs;
		private Label lblScreenTitle, lblScreenDescription;
		private readonly List<ScreenInfo> _screens = new();
		private TabPage tabParser;
		private TabPage tabCompare;
		private TabPage tabCa;
		private TabPage tabValidator;
		private TabPage tabIpk;
		private TabPage tabCert;
		private CompareForm compareCtrl;
		private CaCreatorForm caCtrl;
		private DataValidatorForm validatorCtrl;
		private IpkSigningForm ipkCtrl;
		private CertificationForm certCtrl;
		private TabPage tabReader;
		private CardReaderForm readerCtrl;

		// ── DESIGN TOKENS ───────────────────────────────────────────────
		private static readonly Color Canvas        = Color.FromArgb(244, 246, 250);
		private static readonly Color CardBg        = Color.White;
		private static readonly Color BorderSubtle  = Color.FromArgb(226, 231, 238);
		private static readonly Color Primary       = Color.FromArgb(14, 76, 146);
		private static readonly Color PrimaryHover  = Color.FromArgb(18, 92, 172);
		private static readonly Color PrimaryPress  = Color.FromArgb(10, 58, 112);
		private static readonly Color Danger        = Color.FromArgb(183, 69, 69);
		private static readonly Color TextPrimary   = Color.FromArgb(33, 41, 62);
		private static readonly Color TextSecondary = Color.FromArgb(107, 117, 132);
		private static readonly Color LabelCaption  = Color.FromArgb(140, 149, 165);
		private static readonly Color InputBg       = Color.FromArgb(250, 251, 253);
		private static readonly Color HeaderBg      = Color.FromArgb(14, 76, 146);

		private void InitializeComponent()
		{
			this.Text = "EMV TLV Parser";
			this.WindowState = FormWindowState.Maximized;
			this.MinimumSize = new Size(1120, 720);
			this.FormBorderStyle = FormBorderStyle.Sizable;
			this.StartPosition = FormStartPosition.CenterScreen;
			this.BackColor = Canvas;
			this.Font = new Font("Segoe UI", 9.75f);
			this.AutoScaleMode = AutoScaleMode.Dpi;
			this.KeyPreview = true;

			// Menu
			menuStrip = BuildMenu();

			// Status bar
			statusStrip = BuildStatusBar();

			// Main split container (input | output) — lives inside the Parser tab
			splitMain = new SplitContainer
			{
				Dock = DockStyle.Fill,
				Orientation = Orientation.Vertical,
				BackColor = Canvas,
				SplitterWidth = 8,
				BorderStyle = BorderStyle.None
			};
			splitMain.Panel1.BackColor = Canvas;
			splitMain.Panel2.BackColor = Canvas;
			splitMain.Panel1.Padding = new Padding(0, 0, 4, 0);
			splitMain.Panel2.Padding = new Padding(4, 0, 0, 0);
			splitMain.Panel1.Controls.Add(BuildInputPane());
			splitMain.Panel2.Controls.Add(BuildOutputPane());

			// Tab control hosting Parser + Compare in the same window
			tabParser = new TabPage("  Parser  ")
			{
				BackColor = Canvas,
				Padding = new Padding(8, 8, 8, 8),
				UseVisualStyleBackColor = true
			};
			tabParser.Controls.Add(splitMain);

			compareCtrl = new CompareForm { Dock = DockStyle.Fill };
			tabCompare = new TabPage("  Compare  ")
			{
				BackColor = Canvas,
				Padding = new Padding(8, 8, 8, 8),
				UseVisualStyleBackColor = true
			};
			tabCompare.Controls.Add(compareCtrl);

			caCtrl = new CaCreatorForm { Dock = DockStyle.Fill };
			tabCa = new TabPage("  CA  ")
			{
				BackColor = Canvas,
				Padding = new Padding(8, 8, 8, 8),
				UseVisualStyleBackColor = true
			};
			tabCa.Controls.Add(caCtrl);

			validatorCtrl = new DataValidatorForm { Dock = DockStyle.Fill };
			tabValidator = new TabPage("  Data Validation  ")
			{
				BackColor = Canvas,
				Padding = new Padding(8, 8, 8, 8),
				UseVisualStyleBackColor = true
			};
			tabValidator.Controls.Add(validatorCtrl);

			ipkCtrl = new IpkSigningForm { Dock = DockStyle.Fill };
			tabIpk = new TabPage("  IPK  ")
			{
				BackColor = Canvas,
				Padding = new Padding(8, 8, 8, 8),
				UseVisualStyleBackColor = true
			};
			tabIpk.Controls.Add(ipkCtrl);

			certCtrl = new CertificationForm { Dock = DockStyle.Fill };
			tabCert = new TabPage("  Certification  ")
			{
				BackColor = Canvas,
				Padding = new Padding(8, 8, 8, 8),
				UseVisualStyleBackColor = true
			};
			tabCert.Controls.Add(certCtrl);

			readerCtrl = new CardReaderForm { Dock = DockStyle.Fill };
			readerCtrl.SendToParser += data =>
			{
				txtInput.Text = data;
				tabs.SelectedTab = tabParser;
				BtnParse_Click(this, EventArgs.Empty);
			};
			tabReader = new TabPage("  Card Reader  ")
			{
				BackColor = Canvas,
				Padding = new Padding(8, 8, 8, 8),
				UseVisualStyleBackColor = true
			};
			tabReader.Controls.Add(readerCtrl);

			// Screens: one page each, chosen from the Screens menu (no tab strip).
			tabs = new ScreenHost { Dock = DockStyle.Fill, Font = new Font("Segoe UI Semibold", 9.75f, FontStyle.Bold) };
			RegisterScreen(tabParser, "Data", "Parser", "Parse XEMV / TLV personalisation data into tags, DGIs and records.", Keys.Control | Keys.D1);
			RegisterScreen(tabCompare, "Data", "Compare", "Compare two data sets side by side.", Keys.Control | Keys.D2);
			RegisterScreen(tabCa, "Keys and certificates", "CA", "Create a CA key pair and its certificate record.", Keys.Control | Keys.D3);
			RegisterScreen(tabIpk, "Keys and certificates", "IPK", "Build and sign issuer public key requests.", Keys.Control | Keys.D4);
			RegisterScreen(tabCert, "Keys and certificates", "Certification", "Check personalisation data against the certification rules.", Keys.Control | Keys.D5);
			RegisterScreen(tabValidator, "Data", "Data Validation", "Validate data elements against their formats.", Keys.Control | Keys.D6);
			RegisterScreen(tabReader, "Card", "Card Reader", "Read a card, run transactions and validation checks, and save the report.", Keys.Control | Keys.D7);
			AddExtraScreens();

			// Title of the open screen, in place of the tab strip.
			var header = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Canvas, Padding = new Padding(4, 2, 4, 6) };
			lblScreenTitle = new Label { Dock = DockStyle.Left, AutoSize = true, Font = new Font("Segoe UI Semibold", 15f, FontStyle.Bold), ForeColor = Primary, Padding = new Padding(0, 6, 14, 0) };
			lblScreenDescription = new Label { Dock = DockStyle.Fill, AutoSize = false, Font = new Font("Segoe UI", 9.75f), ForeColor = TextSecondary, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(0, 10, 0, 0) };
			var accent = new Panel { Dock = DockStyle.Bottom, Height = 3, BackColor = Primary };
			header.Controls.Add(lblScreenDescription);
			header.Controls.Add(lblScreenTitle);
			header.Controls.Add(accent);
			tabs.SelectedIndexChanged += (s, e) => ScreenChanged();

			var root = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = Canvas,
				Padding = new Padding(14, 8, 14, 10)
			};
			root.Controls.Add(tabs);
			root.Controls.Add(header);
			menuStrip.Items.Insert(1, BuildScreensMenu());
			ScreenChanged();

			this.Controls.Add(root);
			this.Controls.Add(statusStrip);
			this.Controls.Add(menuStrip);
			this.MainMenuStrip = menuStrip;

			// Initial splitter sizing once the form is laid out.
			this.Shown += (s, e) =>
			{
				try
				{
					splitMain.Panel1MinSize = 360;
					splitMain.Panel2MinSize = 480;
					splitMain.SplitterDistance = (int)(splitMain.Width * 0.42);
				}
				catch { /* ignore if width not ready */ }
			};

			// Ctrl+F focuses search
			this.KeyDown += (s, e) =>
			{
				if (e.Control && e.KeyCode == Keys.F)
				{
					txtSearch?.Focus();
					txtSearch?.SelectAll();
					e.Handled = true;
				}
			};
		}

		// ── MENU BAR ────────────────────────────────────────────────────
		private MenuStrip BuildMenu()
		{
			var strip = new MenuStrip
			{
				BackColor = Color.White,
				Renderer = new ToolStripProfessionalRenderer(new LightMenuColors()),
				Padding = new Padding(6, 3, 0, 3),
				Font = new Font("Segoe UI", 9.25f)
			};

			ToolStripMenuItem mk(string text, EventHandler h = null, Keys shortcut = Keys.None)
			{
				var it = new ToolStripMenuItem(text);
				if (h != null) it.Click += h;
				if (shortcut != Keys.None) it.ShortcutKeys = shortcut;
				return it;
			}

			var file = new ToolStripMenuItem("&File");
			file.DropDownItems.Add(mk("&Open...", (s, e) => BtnBrowse_Click(s, e), Keys.Control | Keys.O));
			file.DropDownItems.Add(mk("&Save Output...", (s, e) => BtnSave_Click(s, e), Keys.Control | Keys.S));
			file.DropDownItems.Add(new ToolStripSeparator());
			file.DropDownItems.Add(mk("E&xit", (s, e) => Close(), Keys.Alt | Keys.F4));

			var edit = new ToolStripMenuItem("&Edit");
			// Not Ctrl+C: a menu shortcut applies to the whole window and would steal
			// plain copying from every text box on every other tab.
			edit.DropDownItems.Add(mk("&Copy Parser Output", (s, e) => BtnCopy_Click(s, e), Keys.Control | Keys.Shift | Keys.C));
			edit.DropDownItems.Add(mk("Clea&r All", (s, e) => BtnClear_Click(s, e)));
			edit.DropDownItems.Add(new ToolStripSeparator());
			edit.DropDownItems.Add(mk("&Find", (s, e) => { txtSearch?.Focus(); txtSearch?.SelectAll(); }, Keys.Control | Keys.F));

			var tools = new ToolStripMenuItem("&Tools");
			tools.DropDownItems.Add(mk("&Parse", (s, e) => BtnParse_Click(s, e), Keys.F5));

			var help = new ToolStripMenuItem("&Help");
			help.DropDownItems.Add(mk("&Glossary", (s, e) => ShowScreen("Glossary")));
			help.DropDownItems.Add(mk("&About", (s, e) => ShowAboutDialog()));
			strip.Items.AddRange(new ToolStripItem[] { file, edit, tools, help });
			return strip;
		}

		// ── STATUS BAR ──────────────────────────────────────────────────
		private StatusStrip BuildStatusBar()
		{
			var strip = new StatusStrip
			{
				BackColor = Color.White,
				SizingGrip = true,
				Padding = new Padding(10, 2, 12, 2),
				Font = new Font("Segoe UI", 9f)
			};

			lblStatus = new ToolStripStatusLabel
			{
				Text = "●  Ready",
				ForeColor = Color.FromArgb(34, 163, 105),
				Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold),
				Spring = true,
				TextAlign = ContentAlignment.MiddleLeft
			};

			var asmVer = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
			lblVersion = new ToolStripStatusLabel
			{
				Text = asmVer != null ? $"EMV TLV Parser  v{asmVer.ToString(3)}" : "EMV TLV Parser",
				ForeColor = TextSecondary,
				TextAlign = ContentAlignment.MiddleRight
			};

			strip.Items.Add(lblStatus);
			strip.Items.Add(lblVersion);
			return strip;
		}

		// ── INPUT PANE ──────────────────────────────────────────────────
		private Control BuildInputPane()
		{
			var card = MakeCard();

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 3,
				BackColor = Color.Transparent,
				Padding = new Padding(18, 14, 18, 14)
			};
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			var lblSection = MakeCaption("INPUT");

			txtInput = new TextBox
			{
				Multiline = true,
				ScrollBars = ScrollBars.Vertical,
				AcceptsReturn = true,
				AcceptsTab = true,
				Dock = DockStyle.Fill,
				Font = new Font("Consolas", 10.25f),
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				Margin = new Padding(0, 0, 0, 10)
			};
			var inputWrap = Bordered(txtInput, 12);

			btnParse = UiKit.PrimaryButton("Parse", 120);
			var btnBrowse = UiKit.GhostButton("Browse", 110);
			btnClear = UiKit.GhostButton("Clear", 90, Danger);
			btnSave = UiKit.GhostButton("Save", 90);
			var btnCopy = UiKit.GhostButton("Copy", 90);

			// One row at fixed proportions: the five actions never wrap onto a
			// second line, however narrow the input pane is dragged.
			var buttonRow = UiKit.ButtonGrid(
				(btnParse, 28f), (btnBrowse, 20f), (btnCopy, 17f), (btnSave, 17f), (btnClear, 18f));
			buttonRow.Margin = new Padding(0, 10, 0, 0);

			btnParse.Click += BtnParse_Click;
			btnBrowse.Click += BtnBrowse_Click;
			btnClear.Click += BtnClear_Click;
			btnSave.Click += BtnSave_Click;
			btnCopy.Click += BtnCopy_Click;

			layout.Controls.Add(lblSection, 0, 0);
			layout.Controls.Add(inputWrap, 0, 1);
			layout.Controls.Add(buttonRow, 0, 2);
			card.Controls.Add(layout);
			return card;
		}

		// ── OUTPUT PANE ─────────────────────────────────────────────────
		private Control BuildOutputPane()
		{
			var card = MakeCard();

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 3,
				BackColor = Color.Transparent,
				Padding = new Padding(18, 14, 18, 14)
			};
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

			var lblSection = MakeCaption("PARSED OUTPUT");

			// Search row
			var searchRow = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 5,
				RowCount = 1,
				Height = UiKit.ControlHeight,
				AutoSize = false,
				BackColor = Color.Transparent,
				Margin = new Padding(0, 0, 0, 10)
			};
			searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
			searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
			searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
			searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
			searchRow.RowStyles.Add(new RowStyle(SizeType.Absolute, UiKit.ControlHeight));

			txtSearch = new TextBox
			{
				Font = new Font("Segoe UI", 10f),
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				PlaceholderText = "Search output (Ctrl+F)...",
				Dock = DockStyle.Fill
			};
			// Same bordered shell, height and focus accent as the form inputs.
			var searchWrap = UiKit.InputShell(txtSearch);
			searchWrap.Margin = new Padding(0);
			searchWrap.Dock = DockStyle.Fill;

			txtSearch.TextChanged += TxtSearch_TextChanged;
			txtSearch.KeyDown += TxtSearch_KeyDown;

			btnSearchPrev = UiKit.GhostButton("Prev", 68);
			btnSearchPrev.Dock = DockStyle.Fill;
			btnSearchPrev.Margin = new Padding(8, 0, 0, 0);
			btnSearchPrev.Click += BtnSearchPrev_Click;

			// Ghost, not filled: Parse is the only primary action on this tab.
			btnSearchNext = UiKit.GhostButton("Next", 68);
			btnSearchNext.Dock = DockStyle.Fill;
			btnSearchNext.Margin = new Padding(8, 0, 0, 0);
			btnSearchNext.Click += BtnSearchNext_Click;

			btnSearchClear = UiKit.GhostButton("Reset", 76, Danger);
			btnSearchClear.Dock = DockStyle.Fill;
			btnSearchClear.Margin = new Padding(8, 0, 0, 0);
			btnSearchClear.Click += BtnSearchClear_Click;

			lblSearchStatus = new Label
			{
				Text = "",
				Font = new Font("Segoe UI", 9f, FontStyle.Bold),
				ForeColor = LabelCaption,
				AutoSize = false,
				Dock = DockStyle.Fill,
				Margin = new Padding(12, 0, 0, 0),
				TextAlign = ContentAlignment.MiddleLeft,
				BackColor = Color.Transparent
			};

			searchRow.Controls.Add(searchWrap, 0, 0);
			searchRow.Controls.Add(btnSearchPrev, 1, 0);
			searchRow.Controls.Add(btnSearchNext, 2, 0);
			searchRow.Controls.Add(btnSearchClear, 3, 0);
			searchRow.Controls.Add(lblSearchStatus, 4, 0);

			txtOutput = new RichTextBox
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				Font = new Font("Consolas", 10.75f, FontStyle.Regular),
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				DetectUrls = false,
				WordWrap = false,
				ScrollBars = RichTextBoxScrollBars.Both,
				Margin = new Padding(0)
			};
			var outputWrap = Bordered(txtOutput, 12);

			layout.Controls.Add(lblSection, 0, 0);
			layout.Controls.Add(searchRow, 0, 1);
			layout.Controls.Add(outputWrap, 0, 2);
			card.Controls.Add(layout);
			return card;
		}

		// ── SHARED UI HELPERS ───────────────────────────────────────────
		private Panel MakeCard()
		{
			var card = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = CardBg,
				Margin = new Padding(0)
			};
			card.Paint += (s, e) =>
			{
				using var pen = new Pen(BorderSubtle, 1);
				e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
			};
			return card;
		}

		private Label MakeCaption(string text) => new Label
		{
			Text = text,
			Dock = DockStyle.Fill,
			Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
			ForeColor = LabelCaption,
			TextAlign = ContentAlignment.MiddleLeft,
			BackColor = Color.Transparent
		};

		private Panel Bordered(Control inner, int padding)
		{
			var wrap = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = inner.BackColor,
				Padding = new Padding(padding),
				Margin = new Padding(0)
			};
			wrap.Paint += (s, e) =>
			{
				using var pen = new Pen(BorderSubtle, 1);
				e.Graphics.DrawRectangle(pen, 0, 0, wrap.Width - 1, wrap.Height - 1);
			};
			inner.Dock = DockStyle.Fill;
			wrap.Controls.Add(inner);
			return wrap;
		}

		private Button PrimaryButton(string text, int width)
		{
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = 36,
				FlatStyle = FlatStyle.Flat,
				BackColor = Primary,
				ForeColor = Color.White,
				Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 8, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 0;
			btn.FlatAppearance.MouseOverBackColor = PrimaryHover;
			btn.FlatAppearance.MouseDownBackColor = PrimaryPress;
			return btn;
		}

		private Button GhostButton(string text, int width, Color? accent = null)
		{
			var c = accent ?? Primary;
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = 36,
				FlatStyle = FlatStyle.Flat,
				BackColor = Color.White,
				ForeColor = c,
				Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 8, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 1;
			btn.FlatAppearance.BorderColor = Color.FromArgb(210, 218, 228);
			btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 252);
			btn.FlatAppearance.MouseDownBackColor = Color.FromArgb(232, 238, 246);
			btn.MouseEnter += (s, e) => btn.FlatAppearance.BorderColor = c;
			btn.MouseLeave += (s, e) => btn.FlatAppearance.BorderColor = Color.FromArgb(210, 218, 228);
			return btn;
		}

		// ── MENU RENDERER (subtle selection color) ──────────────────────
		private class LightMenuColors : ProfessionalColorTable
		{
			public override Color MenuItemSelected => Color.FromArgb(232, 240, 250);
			public override Color MenuItemSelectedGradientBegin => Color.FromArgb(232, 240, 250);
			public override Color MenuItemSelectedGradientEnd => Color.FromArgb(232, 240, 250);
			public override Color MenuItemPressedGradientBegin => Color.FromArgb(216, 228, 244);
			public override Color MenuItemPressedGradientEnd => Color.FromArgb(216, 228, 244);
			public override Color MenuItemBorder => Color.FromArgb(205, 218, 236);
			public override Color MenuBorder => Color.FromArgb(210, 218, 228);
			public override Color ToolStripBorder => Color.FromArgb(226, 231, 238);
			public override Color ImageMarginGradientBegin => Color.White;
			public override Color ImageMarginGradientMiddle => Color.White;
			public override Color ImageMarginGradientEnd => Color.White;
			public override Color ToolStripDropDownBackground => Color.White;
		}
	}
}
