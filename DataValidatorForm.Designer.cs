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
		// Stacked layout (label above field) built from the shared UiKit, so
		// this tab matches IPK Signing. The 96-character field wraps over
		// three lines instead of scrolling sideways in a single-line box.
		private Control BuildFormCard()
		{
			var card = MakeCard();
			var stack = UiKit.FormStack(card);

			UiKit.AddHeader(stack, "DATA VALIDATION",
				"Check that DGI 8000 key data was derived from the expected IMK.");

			txtPan      = UiKit.Field("16 digits", maxLength: 16);
			txtPanSeq   = UiKit.Field("e.g. 01",   maxLength: 2);
			txtImkKey   = UiKit.Field("32 or 48 hex characters", maxLength: 48);
			txt8000Data = UiKit.Field("96 hex characters", maxLength: 96);
			txt8000Data.Multiline = true;
			txt8000Data.WordWrap = true;
			txt8000Data.AcceptsReturn = false;

			lblPan      = UiKit.FieldLabel("PAN");
			lblPanSeq   = UiKit.FieldLabel("PAN sequence");
			lblImkKey   = UiKit.FieldLabel("IMK key");
			lbl8000Data = UiKit.FieldLabel("DGI 8000 data");

			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(lblPan, UiKit.InputShell(txtPan), "Test PANs only."),
				UiKit.FieldBlock(lblPanSeq, UiKit.InputShell(txtPanSeq), "2 digits."),
				leftPercent: 64f));
			UiKit.AddRow(stack, UiKit.FieldBlock(lblImkKey, UiKit.InputShell(txtImkKey),
				"Double or triple length issuer master key, in hex."));
			UiKit.AddRow(stack, UiKit.FieldBlock(lbl8000Data, UiKit.InputShell(txt8000Data, height: 84),
				"The UDK derivation output from DGI 8000."));

			UiKit.AddRow(stack, UiKit.Divider());

			btnValidate = UiKit.PrimaryButton("Validate Data", 150);
			btnClear    = UiKit.GhostButton("Clear", 90, UiKit.Danger);
			UiKit.AddRow(stack, UiKit.ButtonRow(btnValidate, btnClear));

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
