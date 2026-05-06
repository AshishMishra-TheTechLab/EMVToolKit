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
		private Control BuildFormCard()
		{
			var card = MakeCard();

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 2,
				RowCount = 10,
				BackColor = Color.Transparent,
				Padding = new Padding(22, 18, 22, 18)
			};
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			for (int i = 0; i < 6; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));   // spacer
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // buttons (grows when wrapped)
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));   // saved-path label
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // filler

			var title = new Label
			{
				Text = "CA KEY CREATION",
				Dock = DockStyle.Top,
				Height = 22,
				Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = LabelCaption,
				TextAlign = ContentAlignment.MiddleLeft
			};

			// Scheme (dropdown). Standard (not Flat) renders selected text reliably.
			cboScheme = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				Font = new Font("Segoe UI", 10f),
				FlatStyle = FlatStyle.Standard,
				Dock = DockStyle.Fill,
				Margin = new Padding(0, 3, 0, 3)
			};
			// Items populated at runtime from schemes.json (see CaCreatorForm ctor).

			txtLength    = MakeField("e.g. 1984",                        maxLength: 4);
			txtCaIndex   = MakeField("2 hex chars, e.g. AA",             maxLength: 2);
			txtRid       = MakeField("A + 9 hex chars",                   maxLength: 10);
			txtExpiry    = MakeField("MMYY, e.g. 1234",                   maxLength: 4);
			txtServiceId = MakeField("4–8 hex chars (auto-padded to 8)", maxLength: 8);

			lblScheme    = MakeLabel("Scheme");
			lblLength    = MakeLabel("Length");
			lblCaIndex   = MakeLabel("CA Index");
			lblRid       = MakeLabel("RID");
			lblExpiry    = MakeLabel("Expiry");
			lblServiceId = MakeLabel("Service ID");

			// Row arrangement
			int r = 0;
			layout.Controls.Add(lblScheme,    0, r); layout.Controls.Add(WrapInput(cboScheme),    1, r++);
			layout.Controls.Add(lblLength,    0, r); layout.Controls.Add(WrapInput(txtLength),    1, r++);
			layout.Controls.Add(lblCaIndex,   0, r); layout.Controls.Add(WrapInput(txtCaIndex),   1, r++);
			layout.Controls.Add(lblRid,       0, r); layout.Controls.Add(WrapInput(txtRid),       1, r++);
			layout.Controls.Add(lblExpiry,    0, r); layout.Controls.Add(WrapInput(txtExpiry),    1, r++);
			layout.Controls.Add(lblServiceId, 0, r); layout.Controls.Add(WrapInput(txtServiceId), 1, r++);

			// Spacer row
			var spacer = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
			layout.Controls.Add(spacer, 0, r); layout.SetColumnSpan(spacer, 2); r++;

			// Buttons row
			var buttonRow = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = true,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				BackColor = Color.Transparent,
				Padding = new Padding(0, 4, 0, 4)
			};
			btnGenerate = PrimaryButton("Generate CA", 150);
			btnSave     = GhostButton("Save Record…", 130);
			btnClear    = GhostButton("Clear", 90);
			buttonRow.Controls.Add(btnGenerate);
			buttonRow.Controls.Add(btnSave);
			buttonRow.Controls.Add(btnClear);
			layout.Controls.Add(buttonRow, 0, r); layout.SetColumnSpan(buttonRow, 2); r++;

			// Saved-path label (clickable — opens the folder in Explorer)
			lblSavedPath = new LinkLabel
			{
				Text = "",
				Dock = DockStyle.Fill,
				Font = new Font("Segoe UI", 9f),
				LinkColor = Primary,
				ActiveLinkColor = PrimaryPress,
				VisitedLinkColor = Primary,
				LinkBehavior = LinkBehavior.HoverUnderline,
				TextAlign = ContentAlignment.MiddleLeft,
				AutoEllipsis = true,
				BackColor = Color.Transparent,
				Padding = new Padding(2, 0, 2, 0)
			};
			layout.Controls.Add(lblSavedPath, 0, r); layout.SetColumnSpan(lblSavedPath, 2); r++;

			// Title label stacked above the form
			var wrap = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 2,
				BackColor = Color.Transparent,
				Padding = new Padding(0)
			};
			wrap.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
			wrap.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			var titleWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(22, 14, 22, 0) };
			titleWrap.Controls.Add(title);
			wrap.Controls.Add(titleWrap, 0, 0);
			wrap.Controls.Add(layout, 0, 1);

			card.Controls.Add(wrap);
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
				Text = "GENERATED CA KEY",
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
