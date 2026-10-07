using System;
using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	partial class CaCreatorForm
	{
		private System.ComponentModel.IContainer components = null;
		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null)) components.Dispose();
			base.Dispose(disposing);
		}

		// ── Design tokens (kept in sync with the other forms) ───────────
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

		// ── Controls ────────────────────────────────────────────────────
		private ComboBox cboScheme;
		private TextBox txtLength;
		private TextBox txtCaIndex;
		private TextBox txtRid;
		private TextBox txtExpiry;
		private TextBox txtServiceId;
		private Button btnGenerate;
		private Button btnClear;
		private Button btnSave;
		private RichTextBox txtOutput;
		private Label lblScheme, lblLength, lblCaIndex, lblRid, lblExpiry, lblServiceId;
		private LinkLabel lblSavedPath;
		private TextBox txtCaFilePath;
		private Button btnBrowseCa;
		private Label lblCaFile;
		private ToolTip pathTips;

		private void InitializeComponent()
		{
			this.BackColor = Canvas;
			this.Font = new Font("Segoe UI", 9.75f);
			this.AutoScaleMode = AutoScaleMode.Dpi;
			this.Dock = DockStyle.Fill;

			// Left: form card.  Right: output card.
			var split = new SplitContainer
			{
				Dock = DockStyle.Fill,
				Orientation = Orientation.Vertical,
				BackColor = Canvas,
				SplitterWidth = 8,
				BorderStyle = BorderStyle.None
			};
			split.Panel1.BackColor = Canvas;
			split.Panel2.BackColor = Canvas;
			split.Panel1.Padding = new Padding(0, 0, 4, 0);
			split.Panel2.Padding = new Padding(4, 0, 0, 0);
			split.Panel1.Controls.Add(BuildFormCard());
			split.Panel2.Controls.Add(BuildOutputCard());

			this.Controls.Add(split);

			this.Load += (s, e) =>
			{
				try
				{
					split.Panel1MinSize = 380;
					split.Panel2MinSize = 420;
					split.SplitterDistance = (int)(split.Width * 0.42);
				}
				catch { }
			};
		}

		// ── LEFT: form card ─────────────────────────────────────────────
		// Stacked layout (label above field) built from the shared UiKit, so
		// this tab matches IPK Signing. Short values sit two to a row.
		private Control BuildFormCard()
		{
			var card = MakeCard();
			var stack = UiKit.FormStack(card);

			UiKit.AddHeader(stack, "CA KEY CREATION",
				"Generate a CA key pair, or browse an existing CA file.");

			// Existing CA record: parsing it fills the fields below and prints
			// the full breakdown (with signature check) in the output pane.
			pathTips ??= new ToolTip();
			txtCaFilePath = UiKit.PathField("Browse a CA file (.Vxx, .Cxx, .sep)…", pathTips);
			btnBrowseCa   = UiKit.BrowseButton();
			lblCaFile     = UiKit.FieldLabel("Existing CA file");
			UiKit.AddRow(stack, UiKit.FieldBlock(lblCaFile, UiKit.PickerRow(txtCaFilePath, btnBrowseCa), null));

			// Items populated at runtime from schemes.json (see CaCreatorForm ctor).
			cboScheme = UiKit.Dropdown();

			txtLength    = UiKit.Field("e.g. 1984", maxLength: 4);
			txtCaIndex   = UiKit.Field("e.g. AA",   maxLength: 2);
			txtRid       = UiKit.Field("A + 9 hex", maxLength: 10);
			txtExpiry    = UiKit.Field("MMYY",      maxLength: 4);
			txtServiceId = UiKit.Field("4 to 8 hex", maxLength: 8);

			lblScheme    = UiKit.FieldLabel("Scheme");
			lblLength    = UiKit.FieldLabel("Key length");
			lblCaIndex   = UiKit.FieldLabel("CA index");
			lblRid       = UiKit.FieldLabel("RID");
			lblExpiry    = UiKit.FieldLabel("Expiry");
			lblServiceId = UiKit.FieldLabel("Service identifier");

			// Three rows of two keeps the whole form visible at the minimum
			// window height. Related values sit together: the RID follows from
			// the scheme, and the service identifier applies only to some schemes.
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(lblScheme, UiKit.ComboShell(cboScheme), "Sets the RID and record format."),
				UiKit.FieldBlock(lblRid, UiKit.InputShell(txtRid), "Filled from the scheme.")));
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(lblLength, UiKit.InputShell(txtLength), "Bits, divisible by 16."),
				UiKit.FieldBlock(lblCaIndex, UiKit.InputShell(txtCaIndex), "2 hex characters.")));
			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(lblExpiry, UiKit.InputShell(txtExpiry), "Month and year, MMYY."),
				UiKit.FieldBlock(lblServiceId, UiKit.InputShell(txtServiceId), "Not used for MasterCard or Himyan.")));

			UiKit.AddRow(stack, UiKit.Divider());

			btnGenerate = UiKit.PrimaryButton("Generate CA", 140);
			btnSave     = UiKit.GhostButton("Save Record…", 130);
			btnClear    = UiKit.GhostButton("Clear", 90, UiKit.Danger);
			// Fixed proportions so the three actions stay on one line.
			UiKit.AddRow(stack, UiKit.ButtonGrid((btnGenerate, 40f), (btnSave, 37f), (btnClear, 23f)));

			// Saved-path label (clickable — opens the folder in Explorer)
			lblSavedPath = UiKit.SavedPathLink();
			UiKit.AddRow(stack, lblSavedPath);

			return card;
		}

		// ── RIGHT: output card ──────────────────────────────────────────
		private Control BuildOutputCard()
		{
			var card = MakeCard();

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 2,
				BackColor = Color.Transparent,
				Padding = new Padding(22, 14, 22, 14)
			};
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

			var caption = new Label
			{
				Text = "CA KEY DETAILS",
				Dock = DockStyle.Fill,
				Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = LabelCaption,
				TextAlign = ContentAlignment.MiddleLeft,
				BackColor = Color.Transparent
			};

			txtOutput = new RichTextBox
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				Font = new Font("Consolas", 10.25f),
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				DetectUrls = false,
				WordWrap = false,
				ScrollBars = RichTextBoxScrollBars.Both
			};
			var wrap = Bordered(txtOutput, 12);

			layout.Controls.Add(caption, 0, 0);
			layout.Controls.Add(wrap, 0, 1);
			card.Controls.Add(layout);
			return card;
		}

		// ── UI helpers ──────────────────────────────────────────────────
		private Label MakeLabel(string text) => new Label
		{
			Text = text,
			Dock = DockStyle.Fill,
			Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
			ForeColor = TextPrimary,
			TextAlign = ContentAlignment.MiddleLeft,
			BackColor = Color.Transparent,
			Padding = new Padding(0, 0, 10, 0)
		};

		private TextBox MakeField(string placeholder, int maxLength)
		{
			return new TextBox
			{
				Font = new Font("Consolas", 10.25f),
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				PlaceholderText = placeholder,
				MaxLength = maxLength,
				Dock = DockStyle.Fill,
				Margin = new Padding(0, 2, 0, 2)
			};
		}

		private Panel WrapInput(Control inner)
		{
			var wrap = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = InputBg,
				Padding = new Padding(10, 9, 10, 9),
				Margin = new Padding(0, 6, 0, 6)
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

		private Button PrimaryButton(string text, int width)
		{
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = 38,
				FlatStyle = FlatStyle.Flat,
				BackColor = Primary,
				ForeColor = Color.White,
				Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 10, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 0;
			btn.FlatAppearance.MouseOverBackColor = PrimaryHover;
			btn.FlatAppearance.MouseDownBackColor = PrimaryPress;
			return btn;
		}

		private Button GhostButton(string text, int width)
		{
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = 38,
				FlatStyle = FlatStyle.Flat,
				BackColor = Color.White,
				ForeColor = Primary,
				Font = new Font("Segoe UI Semibold", 9.75f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 10, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 1;
			btn.FlatAppearance.BorderColor = Color.FromArgb(210, 218, 228);
			btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 252);
			return btn;
		}
	}
}
