using System;
using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	partial class DataValidatorForm
	{
		private System.ComponentModel.IContainer components = null;
		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null)) components.Dispose();
			base.Dispose(disposing);
		}

		// ── Design tokens ───────────────────────────────────────────────
		private static readonly Color Canvas        = Color.FromArgb(244, 246, 250);
		private static readonly Color CardBg        = Color.White;
		private static readonly Color BorderSubtle  = Color.FromArgb(226, 231, 238);
		private static readonly Color Primary       = Color.FromArgb(14, 76, 146);
		private static readonly Color PrimaryHover  = Color.FromArgb(18, 92, 172);
		private static readonly Color PrimaryPress  = Color.FromArgb(10, 58, 112);
		private static readonly Color TextPrimary   = Color.FromArgb(33, 41, 62);
		private static readonly Color LabelCaption  = Color.FromArgb(140, 149, 165);
		private static readonly Color InputBg       = Color.FromArgb(250, 251, 253);

		// ── Controls ────────────────────────────────────────────────────
		private TextBox txtPan;
		private TextBox txtPanSeq;
		private TextBox txtImkKey;
		private TextBox txt8000Data;
		private Button  btnValidate;
		private Button  btnClear;
		private RichTextBox txtResult;
		private Label lblPan, lblPanSeq, lblImkKey, lbl8000Data;

		private void InitializeComponent()
		{
			this.BackColor = Canvas;
			this.Font = new Font("Segoe UI", 9.75f);
			this.AutoScaleMode = AutoScaleMode.Dpi;
			this.Dock = DockStyle.Fill;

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
					split.SplitterDistance = (int)(split.Width * 0.45);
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
				RowCount = 7,
				BackColor = Color.Transparent,
				Padding = new Padding(22, 18, 22, 18)
			};
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			for (int i = 0; i < 4; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));   // spacer
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // buttons
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // filler

			txtPan      = MakeField("16 numeric digits",                   maxLength: 16);
			txtPanSeq   = MakeField("2 numeric digits",                    maxLength: 2);
			txtImkKey   = MakeField("32 or 48 hex characters",             maxLength: 48);
			txt8000Data = MakeField("96 hex characters (UDK derivation output)", maxLength: 96);

			lblPan      = MakeLabel("PAN");
			lblPanSeq   = MakeLabel("PAN Sequence");
			lblImkKey   = MakeLabel("IMK Key");
			lbl8000Data = MakeLabel("8000 Data");

			int r = 0;
			layout.Controls.Add(lblPan,      0, r); layout.Controls.Add(WrapInput(txtPan),      1, r++);
			layout.Controls.Add(lblPanSeq,   0, r); layout.Controls.Add(WrapInput(txtPanSeq),   1, r++);
			layout.Controls.Add(lblImkKey,   0, r); layout.Controls.Add(WrapInput(txtImkKey),   1, r++);
			layout.Controls.Add(lbl8000Data, 0, r); layout.Controls.Add(WrapInput(txt8000Data), 1, r++);

			var spacer = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
			layout.Controls.Add(spacer, 0, r); layout.SetColumnSpan(spacer, 2); r++;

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
			btnValidate = PrimaryButton("Validate Data", 150);
			btnClear    = GhostButton("Clear", 90);
			buttonRow.Controls.Add(btnValidate);
			buttonRow.Controls.Add(btnClear);
			layout.Controls.Add(buttonRow, 0, r); layout.SetColumnSpan(buttonRow, 2); r++;

			var title = new Label
			{
				Text = "DATA VALIDATION",
				Dock = DockStyle.Top,
				Height = 22,
				Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = LabelCaption,
				TextAlign = ContentAlignment.MiddleLeft
			};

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
				Text = "VALIDATION RESULT",
				Dock = DockStyle.Fill,
				Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = LabelCaption,
				TextAlign = ContentAlignment.MiddleLeft,
				BackColor = Color.Transparent
			};

			txtResult = new RichTextBox
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				Font = new Font("Consolas", 10.5f),
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				DetectUrls = false,
				WordWrap = true,
				ScrollBars = RichTextBoxScrollBars.Vertical
			};
			var wrap = Bordered(txtResult, 12);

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
