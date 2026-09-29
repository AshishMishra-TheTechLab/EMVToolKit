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
			txtData = UiKit.Field("Paste the full XEMV / XPSE / PPSE output…", maxLength: int.MaxValue);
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
			btnCaKeys = UiKit.GhostButton("CA keys…", 100);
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
			UiKit.AddRow(stack, UiKit.FieldBlock(UiKit.FieldLabel("Prepared EMV data"), dataRow,
				"Scheme is detected from the AID. The CA key comes from the dictionary by RID and CA index (8F)."));

			// Issuer master keys and CVK, typed, pre-filled with the shared test values.
			// SMI / SMC default to AC when emptied. The cryptogram method follows the scheme.
			txtImkAc  = UiKit.Field("32 or 48 hex", maxLength: 48);
			txtImkSmi = UiKit.Field("defaults to IMK-AC", maxLength: 48);
			txtImkSmc = UiKit.Field("defaults to IMK-AC", maxLength: 48);
			txtCvk    = UiKit.Field("32 hex", maxLength: 32);
			txtImkAc.Text = txtImkSmi.Text = txtImkSmc.Text = DefaultImk;
			txtCvk.Text = DefaultCvk;
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("IMK-AC"), UiKit.InputShell(txtImkAc), "K-01, K-02"),
				UiKit.FieldBlock(UiKit.FieldLabel("IMK-SMI"), UiKit.InputShell(txtImkSmi), "K-03")));
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("IMK-SMC"), UiKit.InputShell(txtImkSmc), "K-03"),
				UiKit.FieldBlock(UiKit.FieldLabel("CVK"), UiKit.InputShell(txtCvk), "K-04, track 2 iCVV")));

			// Where the CVC / iCVV sits in the track 2 discretionary data (1-based).
			// Empty: K-04 searches the discretionary data and reports the offset.
			txtCvcOffset = UiKit.Field("blank = search", maxLength: 2);
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("CVC offset in discretionary data"), UiKit.InputShell(txtCvcOffset), null),
				new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Color.Transparent }));

			// Run mode: only static checks exist yet, so the choice is not shown.
			// The dropdown is kept (hidden) for the transaction phases.
			cboRunMode = UiKit.Dropdown();
			cboRunMode.Items.Add("Static checks");
			cboRunMode.SelectedIndex = 0;

			UiKit.AddRow(stack, UiKit.Divider());
			btnRun    = UiKit.PrimaryButton("Run checks", 130);
			btnReport = UiKit.GhostButton("Report…", 110);
			btnClear  = UiKit.GhostButton("Clear", 90, UiKit.Danger);
			UiKit.AddRow(stack, UiKit.ButtonGrid((btnRun, 42f), (btnReport, 33f), (btnClear, 25f)));

			// Card image: drawn like the plastic
			var cap = new Label
			{
				Text = "CARD IMAGE", AutoSize = true,
				Font = new Font("Segoe UI", 8.75f, FontStyle.Bold), ForeColor = UiKit.LabelCaption,
				Margin = new Padding(0, 18, 0, 8)
			};
			UiKit.AddRow(stack, cap);
			cardFace = new CardFacePanel();
			UiKit.AddRow(stack, cardFace);

			return card;
		}

		// ── RIGHT: results ──────────────────────────────────────────────
		private Control BuildResultsCard()
		{
			var card = UiKit.Card();
			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6,
				BackColor = Color.Transparent, Padding = new Padding(22, 14, 22, 14)
			};
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));   // caption
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));   // tiles
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));   // bar
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));   // filters
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58));    // list
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 42));    // detail

			layout.Controls.Add(new Label
			{
				Text = "RESULTS", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = UiKit.LabelCaption, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent
			}, 0, 0);

			// Tiles
			var tiles = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 6) };
			for (int i = 0; i < 4; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
			tiles.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // without this the row auto-sizes to the panels' default 100px and clips
			tilePass = Tile("PASSED", Color.FromArgb(20, 110, 50), out var tp);
			tileFail = Tile("FAILED", Color.FromArgb(160, 30, 30), out var tf);
			tileWarn = Tile("WARNINGS", Color.FromArgb(130, 80, 0), out var tw);
			tileSkip = Tile("NOT RUN", Color.FromArgb(91, 101, 119), out var ts);
			tiles.Controls.Add(tp, 0, 0); tiles.Controls.Add(tf, 1, 0); tiles.Controls.Add(tw, 2, 0); tiles.Controls.Add(ts, 3, 0);
			layout.Controls.Add(tiles, 0, 1);

			// Progress bar (three coloured segments)
			var bar = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(232, 236, 242), Margin = new Padding(0, 4, 0, 6), Height = 6 };
			barPass = new Panel { Dock = DockStyle.Left, Width = 0, BackColor = Color.FromArgb(47, 165, 98) };
			barFail = new Panel { Dock = DockStyle.Left, Width = 0, BackColor = Color.FromArgb(208, 74, 74) };
			barWarn = new Panel { Dock = DockStyle.Left, Width = 0, BackColor = Color.FromArgb(228, 177, 62) };
			bar.Controls.Add(barWarn); bar.Controls.Add(barFail); bar.Controls.Add(barPass);
			var barWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(0, 6, 0, 6) };
			barWrap.Controls.Add(bar);
			layout.Controls.Add(barWrap, 0, 2);

			// Filters
			var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, WrapContents = false, Margin = new Padding(0) };
			chipAll = Chip("All"); chipFailed = Chip("Failed only");
			lblCount = new Label { AutoSize = true, ForeColor = UiKit.TextSecondary, Font = new Font("Segoe UI", 9f), Margin = new Padding(12, 7, 0, 0) };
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
				Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false,
				MultiSelect = false, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9.5f),
				BackColor = UiKit.InputBg, ShowGroups = true, HeaderStyle = ColumnHeaderStyle.Nonclickable
			};
			lvResults.Columns.Add("Id", 70);
			lvResults.Columns.Add("Check", 330);
			lvResults.Columns.Add("Status", 80);
			lvResults.Columns.Add("Summary", 420);
			var listWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 0, 8), BackColor = Color.Transparent };
			listWrap.Controls.Add(lvResults);
			layout.Controls.Add(listWrap, 0, 4);

			// Detail
			var detail = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = UiKit.InputBg, Margin = new Padding(0) };
			detail.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
			detail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			var head = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(12, 0, 12, 0) };
			lblDetailTitle = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI Semibold", 9.75f, FontStyle.Bold), ForeColor = UiKit.TextPrimary, Text = "Select a check to see its evidence" };
			lblDetailStatus = new Label { Dock = DockStyle.Right, AutoSize = false, Width = 90, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold) };
			head.Controls.Add(lblDetailTitle); head.Controls.Add(lblDetailStatus);
			txtDetail = new RichTextBox
			{
				Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9.75f),
				BackColor = UiKit.InputBg, ForeColor = UiKit.TextPrimary, WordWrap = false, ScrollBars = RichTextBoxScrollBars.Both, DetectUrls = false
			};
			var detailInner = new Panel { Dock = DockStyle.Fill, BackColor = UiKit.InputBg, Padding = new Padding(12, 8, 12, 8) };
			detailInner.Controls.Add(txtDetail);
			detail.Controls.Add(head, 0, 0);
			detail.Controls.Add(detailInner, 0, 1);
			var detailWrap = new Panel { Dock = DockStyle.Fill, BackColor = UiKit.BorderSubtle, Padding = new Padding(1) };
			detailWrap.Controls.Add(detail);
			layout.Controls.Add(detailWrap, 0, 5);

			card.Controls.Add(layout);
			return card;
		}

		private static Label Tile(string caption, Color numberColor, out Panel tile)
		{
			// A white tile with a coloured accent stripe on the left, the count in
			// large type and the caption under it. Sized so nothing clips at 125% DPI.
			tile = new Panel { Dock = DockStyle.Fill, Height = 60, BackColor = Color.White, Margin = new Padding(0, 0, 10, 0), Padding = new Padding(14, 6, 10, 6) };
			var t = tile;
			t.Paint += (s, e) =>
			{
				using var pen = new Pen(UiKit.BorderSubtle, 1);
				e.Graphics.DrawRectangle(pen, 0, 0, t.Width - 1, t.Height - 1);
				using var accent = new SolidBrush(numberColor);
				e.Graphics.FillRectangle(accent, 1, 1, 4, t.Height - 2);
			};
			var c = new Label { Dock = DockStyle.Fill, Text = caption, Font = new Font("Segoe UI Semibold", 8f, FontStyle.Bold), ForeColor = UiKit.TextSecondary, TextAlign = ContentAlignment.TopLeft, Margin = new Padding(0) };
			var n = new Label { Dock = DockStyle.Fill, Text = "0", Font = new Font("Segoe UI Semibold", 19f, FontStyle.Bold), ForeColor = numberColor, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0) };
			// Two explicit rows: the count takes the space, the caption keeps 18px.
			var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.Transparent, Margin = new Padding(0) };
			grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
			grid.Controls.Add(n, 0, 0);
			grid.Controls.Add(c, 0, 1);
			tile.Controls.Add(grid);
			return n;
		}

		private static Button Chip(string text)
		{
			var b = new Button
			{
				Text = text, AutoSize = true, Height = 26, FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = UiKit.Primary,
				Font = new Font("Segoe UI Semibold", 8.75f, FontStyle.Bold), Margin = new Padding(0, 3, 6, 0), Cursor = Cursors.Hand, Padding = new Padding(4, 0, 4, 0)
			};
			b.FlatAppearance.BorderColor = UiKit.BorderInput;
			return b;
		}
	}
}
