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
		private NavRail nav;
		private Panel emptyOutput;
		private readonly ToolTip tips = new() { InitialDelay = 450, ReshowDelay = 120 };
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

		// Colours live in Theme; these forward to it so the screen code below
		// reads the same way it did before the palette was centralised.
		private static Color Canvas        => Theme.P.Canvas;
		private static Color CardBg        => Theme.P.Surface;
		private static Color BorderSubtle  => Theme.P.Line;
		private static Color Primary       => Theme.P.Accent;
		private static Color Danger        => Theme.P.FailBar;
		private static Color TextPrimary   => Theme.P.Ink;
		private static Color TextSecondary => Theme.P.InkMuted;
		private static Color LabelCaption  => Theme.P.InkFaint;
		private static Color InputBg       => Theme.P.SurfaceRaised;

		private void InitializeComponent()
		{
			Theme.Load();

			this.Text = "EMV Toolkit";
			this.WindowState = FormWindowState.Maximized;
			this.MinimumSize = new Size(1120, 720);
			this.FormBorderStyle = FormBorderStyle.Sizable;
			this.StartPosition = FormStartPosition.CenterScreen;
			this.BackColor = Canvas;
			this.Font = UiFonts.Body;
			this.AutoScaleMode = AutoScaleMode.Dpi;
			this.KeyPreview = true;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);
			Theme.ApplyChrome(this);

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
			splitMain.Panel1.Padding = new Padding(0, 0, Theme.S.Xs, 0);
			splitMain.Panel2.Padding = new Padding(Theme.S.Xs, 0, 0, 0);
			splitMain.Panel1.Controls.Add(BuildInputPane());
			splitMain.Panel2.Controls.Add(BuildOutputPane());
			UiKit.Themed(splitMain, c =>
			{
				c.BackColor = Theme.P.Canvas;
				splitMain.Panel1.BackColor = Theme.P.Canvas;
				splitMain.Panel2.BackColor = Theme.P.Canvas;
			});

			// Every screen is a page of the headerless host; the nav rail picks one.
			TabPage ScreenPage(Control content, string name)
			{
				var page = new TabPage(name) { BackColor = Canvas, Padding = new Padding(0), UseVisualStyleBackColor = false };
				page.Controls.Add(content);
				UiKit.Themed(page, c => c.BackColor = Theme.P.Canvas);
				return page;
			}

			tabParser = ScreenPage(splitMain, "Parser");

			compareCtrl = new CompareForm { Dock = DockStyle.Fill };
			tabCompare = ScreenPage(compareCtrl, "Compare");

			caCtrl = new CaCreatorForm { Dock = DockStyle.Fill };
			tabCa = ScreenPage(caCtrl, "CA");

			validatorCtrl = new DataValidatorForm { Dock = DockStyle.Fill };
			tabValidator = ScreenPage(validatorCtrl, "Data Validation");

			ipkCtrl = new IpkSigningForm { Dock = DockStyle.Fill };
			tabIpk = ScreenPage(ipkCtrl, "IPK");

			certCtrl = new CertificationForm { Dock = DockStyle.Fill };
			tabCert = ScreenPage(certCtrl, "Certification");

			readerCtrl = new CardReaderForm { Dock = DockStyle.Fill };
			tabReader = ScreenPage(readerCtrl, "Card Reader");

			tabs = new ScreenHost { Dock = DockStyle.Fill, Font = UiFonts.BodyStrong };
			RegisterScreen(tabParser, "Data", "Parser", "Parse XEMV / TLV personalisation data into tags, DGIs and records.", Keys.Control | Keys.D1, Glyph.Parser);
			RegisterScreen(tabCompare, "Data", "Compare", "Compare two data sets side by side.", Keys.Control | Keys.D2, Glyph.Compare);
			RegisterScreen(tabValidator, "Data", "Data Validation", "Validate data elements against their formats.", Keys.Control | Keys.D6, Glyph.Validate);
			RegisterScreen(tabCa, "Keys and certificates", "CA", "Create a CA key pair and its certificate record.", Keys.Control | Keys.D3, Glyph.Ca);
			RegisterScreen(tabIpk, "Keys and certificates", "IPK", "Build and sign issuer public key requests.", Keys.Control | Keys.D4, Glyph.Ipk);
			RegisterScreen(tabCert, "Keys and certificates", "Certification", "Check personalisation data against the certification rules.", Keys.Control | Keys.D5, Glyph.Certify);
			RegisterScreen(tabReader, "Card", "Card Reader", "Read a card, run transactions and validation checks, and save the report.", Keys.Control | Keys.D7, Glyph.Reader);
			AddExtraScreens();

			// ── Shell ────────────────────────────────────────────────────
			// Nav rail on the left; title, description and theme toggle above
			// the screen; status bar below.
			nav = new NavRail();
			nav.Bind(_screens);
			nav.ScreenPicked += s => { tabs.SelectedTab = s.Page; ScreenChanged(); };

			var header = BuildHeader();
			tabs.SelectedIndexChanged += (s, e) => ScreenChanged();

			var stage = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = Canvas,
				Padding = new Padding(Theme.S.Lg, 0, Theme.S.Lg, Theme.S.Md)
			};
			UiKit.Themed(stage, c => c.BackColor = Theme.P.Canvas);
			stage.Controls.Add(tabs);
			stage.Controls.Add(header);

			var root = new Panel { Dock = DockStyle.Fill, BackColor = Canvas };
			UiKit.Themed(root, c => c.BackColor = Theme.P.Canvas);
			root.Controls.Add(stage);
			root.Controls.Add(nav);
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

			this.KeyDown += (s, e) =>
			{
				if (e.Control && e.KeyCode == Keys.F)
				{
					txtSearch?.Focus();
					txtSearch?.SelectAll();
					e.Handled = true;
				}
				else if (e.Control && e.KeyCode == Keys.K) { ShowCommandPalette(); e.Handled = true; }
				else if (e.Control && e.KeyCode == Keys.B) { ToggleNav(); e.Handled = true; }
				else if (e.Control && e.Shift && e.KeyCode == Keys.T) { ToggleTheme(); e.Handled = true; }
			};
		}

		// ── HEADER ──────────────────────────────────────────────────────
		// Screen name and description on the left, shell actions on the right.
		private Panel BuildHeader()
		{
			var header = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = Canvas, Padding = new Padding(Theme.S.Xs, Theme.S.Md, 0, Theme.S.Sm) };
			UiKit.Themed(header, c => c.BackColor = Theme.P.Canvas);

			var text = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
			lblScreenTitle = new Label
			{
				Dock = DockStyle.Top,
				AutoSize = false,
				Height = 36,
				Font = UiFonts.Display,
				ForeColor = TextPrimary,
				TextAlign = ContentAlignment.MiddleLeft
			};
			lblScreenDescription = new Label
			{
				Dock = DockStyle.Top,
				AutoSize = false,
				Height = 18,
				Font = UiFonts.Micro,
				ForeColor = TextSecondary,
				TextAlign = ContentAlignment.MiddleLeft,
				AutoEllipsis = true
			};
			UiKit.Themed(lblScreenTitle, c => c.ForeColor = Theme.P.Ink);
			UiKit.Themed(lblScreenDescription, c => c.ForeColor = Theme.P.InkMuted);
			text.Controls.Add(lblScreenDescription);
			text.Controls.Add(lblScreenTitle);

			var actions = new FlowLayoutPanel
			{
				Dock = DockStyle.Right,
				FlowDirection = FlowDirection.RightToLeft,
				AutoSize = true,
				WrapContents = false,
				BackColor = Color.Transparent,
				Padding = new Padding(0, Theme.S.Xs, 0, 0)
			};
			var themeBtn = UiKit.IconButton(Glyph.Theme, "Toggle dark mode (Ctrl+Shift+T)", tips);
			themeBtn.Click += (s, e) => ToggleTheme();
			var paletteBtn = UiKit.IconButton(Glyph.Search, "Find a screen or command (Ctrl+K)", tips);
			paletteBtn.Click += (s, e) => ShowCommandPalette();
			var railBtn = UiKit.IconButton(Glyph.Menu, "Collapse the sidebar (Ctrl+B)", tips);
			railBtn.Click += (s, e) => ToggleNav();
			actions.Controls.Add(themeBtn);
			actions.Controls.Add(paletteBtn);
			actions.Controls.Add(railBtn);

			header.Controls.Add(text);
			header.Controls.Add(actions);
			return header;
		}

		private void ToggleNav() => nav.IsCollapsed = !nav.IsCollapsed;

		private void ToggleTheme()
		{
			Theme.Toggle();
			Theme.Save();
			menuStrip.Renderer = new ToolStripProfessionalRenderer(new ShellMenuColors());
			menuStrip.BackColor = Theme.P.TitleBarBg;
			menuStrip.ForeColor = Theme.P.Ink;
			statusStrip.BackColor = Theme.P.StatusBg;
			Invalidate(true);
		}

		private void ShowCommandPalette()
		{
			var commands = _screens.Select(s => new CommandPalette.Command(
					s.Group, s.Title, s.Description,
					() => { tabs.SelectedTab = s.Page; ScreenChanged(); }))
				.Concat(new[]
				{
					new CommandPalette.Command("Action", "Parse input", "Parse the data in the Parser screen", () => { ShowScreen("Parser"); BtnParse_Click(this, EventArgs.Empty); }),
					new CommandPalette.Command("Action", "Open file…", "Load data into the Parser", () => { ShowScreen("Parser"); BtnBrowse_Click(this, EventArgs.Empty); }),
					new CommandPalette.Command("Action", "Save parsed output…", "", () => BtnSave_Click(this, EventArgs.Empty)),
					new CommandPalette.Command("Action", "Copy parsed output", "", () => BtnCopy_Click(this, EventArgs.Empty)),
					new CommandPalette.Command("Action", "Clear parser", "", () => BtnClear_Click(this, EventArgs.Empty)),
					new CommandPalette.Command("View", "Toggle dark mode", "Switch between the light and dark palette", ToggleTheme),
					new CommandPalette.Command("View", "Toggle sidebar", "", ToggleNav),
					new CommandPalette.Command("Help", "About", "", ShowAboutDialog)
				});
			CommandPalette.Show(this, Bounds, commands);
		}

		// ── MENU BAR ────────────────────────────────────────────────────
		// File, Edit, Tools and Help only: the nav rail replaced the Screens menu.
		private MenuStrip BuildMenu()
		{
			var strip = new MenuStrip
			{
				BackColor = Theme.P.TitleBarBg,
				ForeColor = Theme.P.Ink,
				Renderer = new ToolStripProfessionalRenderer(new ShellMenuColors()),
				Padding = new Padding(Theme.S.Sm, 3, 0, 3),
				Font = UiFonts.Body
			};
			UiKit.Themed(strip, c => { c.BackColor = Theme.P.TitleBarBg; c.ForeColor = Theme.P.Ink; });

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

			edit.DropDownItems.Add(mk("Find a &screen or command", (s, e) => ShowCommandPalette(), Keys.Control | Keys.K));

			var tools = new ToolStripMenuItem("&Tools");
			tools.DropDownItems.Add(mk("&Parse", (s, e) => BtnParse_Click(s, e), Keys.F5));

			var view = new ToolStripMenuItem("&View");
			view.DropDownItems.Add(mk("Toggle &sidebar", (s, e) => ToggleNav(), Keys.Control | Keys.B));
			view.DropDownItems.Add(mk("Toggle &dark mode", (s, e) => ToggleTheme(), Keys.Control | Keys.Shift | Keys.T));

			var help = new ToolStripMenuItem("&Help");
			help.DropDownItems.Add(mk("&Glossary", (s, e) => ShowScreen("Glossary")));
			help.DropDownItems.Add(mk("&About", (s, e) => ShowAboutDialog()));
			strip.Items.AddRange(new ToolStripItem[] { file, edit, view, tools, help });
			return strip;
		}

		// ── STATUS BAR ──────────────────────────────────────────────────
		private StatusStrip BuildStatusBar()
		{
			var strip = new StatusStrip
			{
				BackColor = Theme.P.StatusBg,
				SizingGrip = true,
				Padding = new Padding(Theme.S.Md, 2, Theme.S.Md, 2),
				Font = UiFonts.Micro
			};
			UiKit.Themed(strip, c => c.BackColor = Theme.P.StatusBg);

			lblStatus = new ToolStripStatusLabel
			{
				Text = "●  Ready",
				ForeColor = Theme.P.PassBar,
				Font = UiFonts.MicroStrong,
				Spring = true,
				TextAlign = ContentAlignment.MiddleLeft
			};

			var asmVer = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
			lblVersion = new ToolStripStatusLabel
			{
				Text = asmVer != null ? $"EMV Toolkit  v{asmVer.ToString(3)}" : "EMV Toolkit",
				ForeColor = TextSecondary,
				TextAlign = ContentAlignment.MiddleRight
			};

			strip.Items.Add(lblStatus);
			strip.Items.Add(lblVersion);
			return strip;
		}

		// ── INPUT PANE ──────────────────────────────────────────────────
		// Icon toolbar in the card header, the data well below it, and Parse as
		// the single filled action.
		private Control BuildInputPane()
		{
			var btnBrowse = UiKit.IconButton(Glyph.Open, "Open a file (Ctrl+O)", tips);
			var btnCopy   = UiKit.IconButton(Glyph.Copy, "Copy parsed output", tips);
			var btnSaveIc = UiKit.IconButton(Glyph.Save, "Save parsed output (Ctrl+S)", tips);
			var btnClearIc= UiKit.IconButton(Glyph.Clear, "Clear input and output", tips);

			var card = UiKit.SectionCard("Input", out var body, btnClearIc, btnSaveIc, btnCopy, btnBrowse);
			body.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 2,
				BackColor = Color.Transparent
			};
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

			txtInput = new TextBox
			{
				Multiline = true,
				ScrollBars = ScrollBars.Vertical,
				AcceptsReturn = true,
				AcceptsTab = true,
				Dock = DockStyle.Fill,
				Font = UiFonts.Mono,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				Margin = new Padding(0)
			};
			UiKit.Themed(txtInput, c => { c.BackColor = Theme.P.SurfaceSunken; c.ForeColor = Theme.P.Ink; });
			var inputWrap = UiKit.Sunken(txtInput);
			inputWrap.Margin = new Padding(0, 0, 0, Theme.S.Md);

			btnParse = UiKit.PrimaryButton("Parse", 120);
			btnSave = btnSaveIc;
			btnClear = btnClearIc;

			btnParse.Click += BtnParse_Click;
			btnBrowse.Click += BtnBrowse_Click;
			btnClearIc.Click += BtnClear_Click;
			btnSaveIc.Click += BtnSave_Click;
			btnCopy.Click += BtnCopy_Click;

			var actions = UiKit.ButtonRow(btnParse);
			actions.Margin = new Padding(0);

			layout.Controls.Add(inputWrap, 0, 0);
			layout.Controls.Add(actions, 0, 1);
			body.Controls.Add(layout);
			return card;
		}

		// ── OUTPUT PANE ─────────────────────────────────────────────────
		// Find bar with hit count and chevron navigation, then the output well
		// over an empty state that shows until the first parse.
		private Control BuildOutputPane()
		{
			var card = UiKit.SectionCard("Parsed output", out var body);
			body.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 2,
				BackColor = Color.Transparent
			};
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, UiKit.ControlHeight + Theme.S.Md));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

			var searchRow = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 4,
				RowCount = 1,
				BackColor = Color.Transparent,
				Margin = new Padding(0, 0, 0, Theme.S.Md)
			};
			searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
			searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
			searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
			searchRow.RowStyles.Add(new RowStyle(SizeType.Absolute, UiKit.ControlHeight));

			txtSearch = new TextBox
			{
				Font = UiFonts.Body,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				PlaceholderText = "Find in output (Ctrl+F)",
				Dock = DockStyle.Fill
			};
			var searchWrap = UiKit.InputShell(txtSearch);
			searchWrap.Margin = new Padding(0);
			searchWrap.Dock = DockStyle.Fill;

			txtSearch.TextChanged += TxtSearch_TextChanged;
			txtSearch.KeyDown += TxtSearch_KeyDown;

			lblSearchStatus = new Label
			{
				Text = "",
				Font = UiFonts.Micro,
				ForeColor = LabelCaption,
				AutoSize = false,
				Dock = DockStyle.Fill,
				Margin = new Padding(Theme.S.Md, 0, Theme.S.Xs, 0),
				TextAlign = ContentAlignment.MiddleRight,
				BackColor = Color.Transparent
			};
			UiKit.Themed(lblSearchStatus, c => c.ForeColor = Theme.P.InkFaint);

			btnSearchPrev = UiKit.IconButton(Glyph.ChevronUp, "Previous match (Shift+Enter)", tips);
			btnSearchPrev.Dock = DockStyle.Fill;
			btnSearchPrev.Margin = new Padding(0);
			btnSearchPrev.Click += BtnSearchPrev_Click;

			btnSearchNext = UiKit.IconButton(Glyph.ChevronDown, "Next match (Enter)", tips);
			btnSearchNext.Dock = DockStyle.Fill;
			btnSearchNext.Margin = new Padding(2, 0, 0, 0);
			btnSearchNext.Click += BtnSearchNext_Click;

			// The reset action now lives on the find box itself via Escape.
			btnSearchClear = UiKit.IconButton(Glyph.Close, "Clear the search (Esc)", tips);
			btnSearchClear.Visible = false;
			btnSearchClear.Click += BtnSearchClear_Click;

			searchRow.Controls.Add(searchWrap, 0, 0);
			searchRow.Controls.Add(lblSearchStatus, 1, 0);
			searchRow.Controls.Add(btnSearchPrev, 2, 0);
			searchRow.Controls.Add(btnSearchNext, 3, 0);

			txtOutput = new RichTextBox
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				Font = UiFonts.Mono,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				DetectUrls = false,
				WordWrap = false,
				ScrollBars = RichTextBoxScrollBars.Both,
				Margin = new Padding(0)
			};
			// Setting ForeColor on a RichTextBox recolours every character, wiping the
			// syntax colours; the output is redrawn with the new palette instead.
			UiKit.Themed(txtOutput, c => { c.BackColor = Theme.P.SurfaceSunken; RecolorOutput(); });

			// Both fill the same cell; the empty state sits on top until the
			// first parse puts text in the box.
			emptyOutput = UiKit.EmptyState(Glyph.Empty, "Nothing parsed yet",
				"Paste XEMV or TLV data on the left and press Parse, or open a file from the input toolbar.");
			var well = UiKit.Sunken(txtOutput);
			var stack = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
			stack.Controls.Add(emptyOutput);
			stack.Controls.Add(well);
			emptyOutput.BringToFront();
			txtOutput.TextChanged += (s, e) => emptyOutput.Visible = txtOutput.TextLength == 0;

			layout.Controls.Add(searchRow, 0, 0);
			layout.Controls.Add(stack, 0, 1);
			body.Controls.Add(layout);
			return card;
		}

		// ── MENU RENDERER ───────────────────────────────────────────────
		// Reads the palette on each call so the menu follows the theme.
		private class ShellMenuColors : ProfessionalColorTable
		{
			public override Color MenuItemSelected => Theme.P.AccentSubtle;
			public override Color MenuItemSelectedGradientBegin => Theme.P.AccentSubtle;
			public override Color MenuItemSelectedGradientEnd => Theme.P.AccentSubtle;
			public override Color MenuItemPressedGradientBegin => Theme.Mix(Theme.P.AccentSubtle, Theme.P.Accent, 0.15);
			public override Color MenuItemPressedGradientEnd => Theme.Mix(Theme.P.AccentSubtle, Theme.P.Accent, 0.15);
			public override Color MenuItemBorder => Theme.P.AccentRing;
			public override Color MenuBorder => Theme.P.LineStrong;
			public override Color ToolStripBorder => Theme.P.Line;
			public override Color ImageMarginGradientBegin => Theme.P.Surface;
			public override Color ImageMarginGradientMiddle => Theme.P.Surface;
			public override Color ImageMarginGradientEnd => Theme.P.Surface;
			public override Color ToolStripDropDownBackground => Theme.P.Surface;
			public override Color SeparatorDark => Theme.P.Line;
			public override Color SeparatorLight => Theme.P.Line;
		}
	}
}
