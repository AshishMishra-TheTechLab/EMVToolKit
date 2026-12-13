using System;
using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	// Layout only, built from UiKit. Left: inputs and the card-image summary.
	// Right: result tiles, the check list, and the evidence for the selected check.
	partial class CertificationForm
	{
		private System.ComponentModel.IContainer components = null;
		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null)) components.Dispose();
			base.Dispose(disposing);
		}

		// ── Controls ────────────────────────────────────────────────────
		private TextBox  txtData;
		private Button   btnBrowseData;
		private TextBox  txtImkAc, txtImkSmi, txtImkSmc, txtCvk, txtCvcOffset;
		private ComboBox cboRunMode;
		private Button   btnRun, btnReport, btnClear, btnCaKeys;
		private CardFacePanel cardFace;
		private ToolTip  tips;

		// Shared test values (from the MULTOS test tool and the Visa CVV guide).
		public const string DefaultImk = "6E46FE409DF704BCA75E7FF270B65E73";
		public const string DefaultCvk = "B3D338CE5BB3DA89B3A27664E9EA9494";

		private Label tilePass, tileFail, tileWarn, tileSkip;
		private Panel  barPass, barFail, barWarn;
		private Button chipAll, chipFailed, btnClearResults;
		private Label  lblCount;
		private ListView lvResults;
		private RichTextBox txtDetail;
		private Label lblDetailTitle, lblDetailStatus;

		private void InitializeComponent()
		{
			components = new System.ComponentModel.Container();
			tips = new ToolTip(components);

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
			split.Panel2.Controls.Add(BuildResultsCard());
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

		// ── LEFT: inputs ────────────────────────────────────────────────
		private Control BuildInputCard()
		{
			var card = UiKit.Card();
			var stack = UiKit.FormStack(card);

			UiKit.AddHeader(stack, "CERTIFICATION",
				"Check prepared card data against the scheme test pack.");

			// Prepared EMV data: multi-line box + Browse
			txtData = UiKit.Field("Paste the full XEMV / XPSE / PPSE output, or browse an ALU…", maxLength: int.MaxValue);
			txtData.Multiline = true;
			txtData.WordWrap = true;
			txtData.ScrollBars = ScrollBars.Vertical;
			txtData.AcceptsReturn = true;
			btnBrowseData = UiKit.BrowseButton();
			var dataRow = new TableLayoutPanel
			{
				Dock = DockStyle.Top, Height = 132, ColumnCount = 2, RowCount = 1,
				BackColor = Color.Transparent, Margin = new Padding(0)
			};
			dataRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			dataRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, btnBrowseData.Width + 8));
			dataRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 132));
			var dataShell = UiKit.InputShell(txtData, height: 132);
			dataShell.Dock = DockStyle.Fill;
			// Browse and CA keys… stacked beside the data box. The CA key itself is
			// never typed: it is looked up by RID and CA index (8F) in the dictionary.
			btnCaKeys = UiKit.GhostButton("CA keys…", 112, Glyph.CaKeys, "Manage certification authority public keys");
			var side = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(8, 0, 0, 0) };
			btnCaKeys.Dock = DockStyle.Top;
			btnCaKeys.Margin = new Padding(0);
			btnBrowseData.Dock = DockStyle.Top;
			btnBrowseData.Margin = new Padding(0);
			var gap = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Color.Transparent };
			side.Controls.Add(btnCaKeys);      // docking order: last added docks first
			side.Controls.Add(gap);
			side.Controls.Add(btnBrowseData);
			dataRow.Controls.Add(dataShell, 0, 0);
			dataRow.Controls.Add(side, 1, 0);
			UiKit.AddRow(stack, UiKit.FieldBlock(UiKit.FieldLabel("Prepared EMV data or ALU"), dataRow,
				"XEMV text or a MULTOS ALU (.alu). Scheme is detected from the AID. The CA key comes from the dictionary by RID and CA index (8F)."));

			// Issuer master keys and CVK, typed, pre-filled with the shared test values.
			// SMI / SMC default to AC when emptied. The cryptogram method follows the scheme.
			txtImkAc  = UiKit.Field("32 or 48 hex", maxLength: 48);
			txtImkSmi = UiKit.Field("defaults to IMK-AC", maxLength: 48);
			txtImkSmc = UiKit.Field("defaults to IMK-AC", maxLength: 48);
			txtCvk    = UiKit.Field("32 hex", maxLength: 32);
			txtImkAc.Text = txtImkSmi.Text = txtImkSmc.Text = DefaultImk;
			txtCvk.Text = DefaultCvk;
			var lblAc = UiKit.FieldLabel("IMK-AC"); var lblSmi = UiKit.FieldLabel("IMK-SMI"); var lblSmc = UiKit.FieldLabel("IMK-SMC");
			KeyFieldCheck.Attach(txtImkAc, lblAc); KeyFieldCheck.Attach(txtImkSmi, lblSmi); KeyFieldCheck.Attach(txtImkSmc, lblSmc);
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(lblAc, UiKit.InputShell(txtImkAc), "K-01, K-02"),
				UiKit.FieldBlock(lblSmi, UiKit.InputShell(txtImkSmi), "K-03")));
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(lblSmc, UiKit.InputShell(txtImkSmc), "K-03"),
				UiKit.FieldBlock(UiKit.FieldLabel("CVK"), UiKit.InputShell(txtCvk), "K-04, track 2 iCVV")));

			// Where the CVC / iCVV sits in the track 2 discretionary data (0-based: 0 = first digit).
			// Empty: K-04 searches the discretionary data and reports the offset.
			txtCvcOffset = UiKit.Field("0 = first digit; blank = search", maxLength: 2);
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("CVC offset in discretionary data (from 0)"), UiKit.InputShell(txtCvcOffset), null),
				new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Color.Transparent }));

			// Run mode: only static checks exist yet, so the choice is not shown.
			// The dropdown is kept (hidden) for the transaction phases.
			cboRunMode = UiKit.Dropdown();
			cboRunMode.Items.Add("Static checks");
			cboRunMode.SelectedIndex = 0;

			UiKit.AddRow(stack, UiKit.Divider());
			btnRun    = UiKit.PrimaryButton("Run checks", 140, Glyph.Check, "Run all certification checks");
			btnReport = UiKit.GhostButton("Report…", 120, Glyph.Report, "Create the certification report");
			btnClear  = UiKit.GhostButton("Clear", 96, Glyph.Clear, "Clear certification results", accent: UiKit.Danger);
			UiKit.AddRow(stack, UiKit.ButtonGrid((btnRun, 42f), (btnReport, 33f), (btnClear, 25f)));

			// Card image: drawn like the plastic
			var cap = UiKit.SectionCaption("Card image");
			cap.AutoSize = true;
			cap.Margin = new Padding(0, Theme.S.Lg, 0, Theme.S.Sm);
			UiKit.AddRow(stack, cap);
			cardFace = new CardFacePanel();
			UiKit.AddRow(stack, cardFace);

			return card;
		}

		// ── RIGHT: results ──────────────────────────────────────────────
		private Control BuildResultsCard()
		{
			var card = UiKit.SectionCard("Results", out var body);
			body.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);
			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6,
				BackColor = Color.Transparent
			};
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));    // caption now lives in the card header
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));   // tiles
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));   // bar
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));   // filters
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58));    // list
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 42));    // detail

			// Tiles
			var tiles = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 6) };
			for (int i = 0; i < 4; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
			tiles.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // without this the row auto-sizes to the panels' default 100px and clips
			tilePass = Tile("Passed",   Theme.Status.Pass, out var tp);
			tileFail = Tile("Failed",   Theme.Status.Fail, out var tf);
			tileWarn = Tile("Warnings", Theme.Status.Warn, out var tw);
			tileSkip = Tile("Not run",  Theme.Status.Idle, out var ts);
			tiles.Controls.Add(tp, 0, 0); tiles.Controls.Add(tf, 1, 0); tiles.Controls.Add(tw, 2, 0); tiles.Controls.Add(ts, 3, 0);
			layout.Controls.Add(tiles, 0, 1);

			// Progress bar (three coloured segments)
			var bar = new Panel { Dock = DockStyle.Fill, BackColor = Theme.P.IdleBg, Margin = new Padding(0, 4, 0, 6), Height = 6 };
			UiKit.Themed(bar, c => c.BackColor = Theme.P.IdleBg);
			barPass = new Panel { Dock = DockStyle.Left, Width = 0, BackColor = Theme.P.PassBar };
			barFail = new Panel { Dock = DockStyle.Left, Width = 0, BackColor = Theme.P.FailBar };
			barWarn = new Panel { Dock = DockStyle.Left, Width = 0, BackColor = Theme.P.WarnBar };
			UiKit.Themed(barPass, c => c.BackColor = Theme.P.PassBar);
			UiKit.Themed(barFail, c => c.BackColor = Theme.P.FailBar);
			UiKit.Themed(barWarn, c => c.BackColor = Theme.P.WarnBar);
			bar.Controls.Add(barWarn); bar.Controls.Add(barFail); bar.Controls.Add(barPass);
			var barWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(0, 6, 0, 6) };
			barWrap.Controls.Add(bar);
			layout.Controls.Add(barWrap, 0, 2);

			// Filters
			var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, WrapContents = false, Margin = new Padding(0) };
			chipAll = Chip("All"); chipFailed = Chip("Failed only");
			lblCount = new Label { AutoSize = true, ForeColor = UiKit.TextSecondary, Font = UiFonts.Micro, Margin = new Padding(Theme.S.Md, 9, 0, 0) };
			filters.Controls.Add(chipAll); filters.Controls.Add(chipFailed); filters.Controls.Add(lblCount);
			// Clears the results only; the inputs on the left stay as they are.
			btnClearResults = Chip("Clear results");
			btnClearResults.ForeColor = UiKit.Danger;
			btnClearResults.Dock = DockStyle.Right;
			var filterRow = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
			filters.Dock = DockStyle.Fill;
			filterRow.Controls.Add(filters);
			filterRow.Controls.Add(btnClearResults);
			layout.Controls.Add(filterRow, 0, 3);

			// Check list
			lvResults = new ListView
			{
				Dock = DockStyle.Fill, View = View.Details, HideSelection = false,
				MultiSelect = false, ShowGroups = true, HeaderStyle = ColumnHeaderStyle.Nonclickable
			};
			lvResults.Columns.Add("Id", 70);
			lvResults.Columns.Add("Check", 330);
			lvResults.Columns.Add("Status", 90);
			lvResults.Columns.Add("Summary", 420);
			UiKit.StyleList(lvResults, 2,
				item => item.Tag is CheckResult r ? Semantic(r.Status) : Theme.Status.Idle,
				cellColor: (item, column) =>
					column == 3 && item.Tag is CheckResult { Status: CheckStatus.Fail } ? Theme.Fg(Theme.Status.Fail) : null);
			var listWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 0, Theme.S.Sm), BackColor = Color.Transparent };
			listWrap.Controls.Add(UiKit.Sunken(lvResults, 1));
			layout.Controls.Add(listWrap, 0, 4);

			// Detail: header line with a status pill, then the evidence.
			var detail = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.Transparent, Margin = new Padding(0) };
			detail.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
			detail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			var head = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(Theme.S.Xs, 0, Theme.S.Xs, 0) };
			lblDetailTitle = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = UiFonts.BodyStrong, ForeColor = UiKit.TextPrimary, Text = "Select a check to see its evidence" };
			lblDetailStatus = new Label { Dock = DockStyle.Right, AutoSize = false, Width = 92, TextAlign = ContentAlignment.MiddleCenter, Font = UiFonts.MicroStrong, BackColor = Color.Transparent };
			UiKit.Themed(lblDetailTitle, c => c.ForeColor = Theme.P.Ink);
			// The pill is painted so it follows the theme and keeps the rounded shape.
			lblDetailStatus.Paint += (s, e) =>
			{
				if (lblDetailStatus.Tag is Theme.Status st && lblDetailStatus.Text.Length > 0)
					UiKit.DrawPill(e.Graphics, lblDetailStatus.ClientRectangle, lblDetailStatus.Text, st, lblDetailStatus.Font);
			};
			head.Controls.Add(lblDetailTitle); head.Controls.Add(lblDetailStatus);
			txtDetail = new RichTextBox
			{
				Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = UiFonts.Mono,
				BackColor = Theme.P.SurfaceSunken, ForeColor = UiKit.TextPrimary, WordWrap = false, ScrollBars = RichTextBoxScrollBars.Both, DetectUrls = false
			};
			// No ForeColor: on a RichTextBox it recolours every character; the detail is redrawn instead.
			UiKit.Themed(txtDetail, c => { c.BackColor = Theme.P.SurfaceSunken; ShowSelected(); });
			detail.Controls.Add(head, 0, 0);
			detail.Controls.Add(UiKit.Sunken(txtDetail, Theme.S.Sm), 0, 1);
			layout.Controls.Add(detail, 0, 5);

			body.Controls.Add(layout);
			return card;
		}

		private static Label Tile(string caption, Theme.Status status, out Panel tile)
		{
			tile = UiKit.MetricTile(caption, status, out var value, out _);
			tile.Margin = new Padding(0, 0, Theme.S.Sm, 0);
			var number = value;
			UiKit.Themed(value, c => c.ForeColor = Theme.Bar(status));
			return number;
		}

		// Filter pill. The toggle state is driven by CertificationForm, so this
		// only supplies the look and leaves Click to the caller.
		private static Button Chip(string text)
		{
			var b = new Button
			{
				Text = text, AutoSize = false, Height = 28, FlatStyle = FlatStyle.Flat,
				Font = UiFonts.MicroStrong, Margin = new Padding(0, 3, Theme.S.Sm, 0),
				Cursor = Cursors.Hand, UseVisualStyleBackColor = false
			};
			b.FlatAppearance.BorderSize = 0;
			b.Width = TextRenderer.MeasureText(text, b.Font).Width + Theme.S.Xl;

			bool hover = false;
			b.MouseEnter += (s, e) => { hover = true; b.Invalidate(); };
			b.MouseLeave += (s, e) => { hover = false; b.Invalidate(); };
			UiKit.Themed(b, c => c.Invalidate());
			b.Paint += (s, e) =>
			{
				var g = e.Graphics;
				g.Clear(UiKit.EffectiveBack(b));
				g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
				// CertificationForm marks the active filter by setting ForeColor.
				bool on = b.Tag as string == "on";
				var tint = b.ForeColor == Theme.P.FailBar ? Theme.P.FailBar : Theme.P.Accent;
				var rect = new Rectangle(0, 0, b.Width - 1, b.Height - 1);
				using var path = UiKit.Rounded(rect, rect.Height / 2);
				using (var br = new SolidBrush(on ? tint : hover ? UiKit.HoverFill : Theme.P.Surface)) g.FillPath(br, path);
				if (!on) using (var p = new Pen(hover ? tint : Theme.P.LineStrong, 1)) g.DrawPath(p, path);
				TextRenderer.DrawText(g, b.Text, b.Font, b.ClientRectangle,
					on ? (Theme.IsDark ? Theme.P.Canvas : Color.White) : tint,
					TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
			};
			return b;
		}
	}
}
