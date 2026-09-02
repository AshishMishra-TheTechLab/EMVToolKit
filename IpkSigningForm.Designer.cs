using System;
using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	partial class IpkSigningForm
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
		private TextBox  txtRequestPath;
		private TextBox  txtCaKeyPath;
		private TextBox  txtCaIndex;
		private Button   btnBrowse;
		private Button   btnBrowseCaKey;
		private Button   btnSign;
		private Button   btnClear;
		private RichTextBox txtOutput;
		private Label lblScheme, lblRequestFile, lblCaKeyPair, lblCaIndex;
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
				RowCount = 8,
				BackColor = Color.Transparent,
				Padding = new Padding(22, 18, 22, 18)
			};
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));   // Scheme
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));   // Request file row
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));   // CA Key Pair file row
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));   // CA Index
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));   // spacer
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // buttons
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));   // saved-path label
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // filler

			var title = new Label
			{
				Text = "IPK SIGNING",
				Dock = DockStyle.Top,
				Height = 22,
				Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = LabelCaption,
				TextAlign = ContentAlignment.MiddleLeft
			};

			// Scheme dropdown — items populated at runtime from schemes.json.
			cboScheme = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				Font = new Font("Segoe UI", 10f),
				FlatStyle = FlatStyle.Standard,
				Dock = DockStyle.Fill,
				Margin = new Padding(0, 3, 0, 3)
			};

			// Read-only file path field paired with a Browse button.
			txtRequestPath = new TextBox
			{
				Font = new Font("Consolas", 10.25f),
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				PlaceholderText = "Choose an IPK request file (.inp, .sip, .bin)",
				ReadOnly = true,
				Dock = DockStyle.Fill,
				Margin = new Padding(0, 2, 0, 2)
			};
			btnBrowse = GhostButton("Browse…", 110);
			btnBrowse.Margin = new Padding(8, 0, 0, 0);

			var requestRow = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 2,
				RowCount = 1,
				BackColor = Color.Transparent,
				Margin = new Padding(0, 6, 0, 6)
			};
			requestRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			requestRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			requestRow.Controls.Add(WrapInput(txtRequestPath), 0, 0);
			requestRow.Controls.Add(btnBrowse, 1, 0);

			// CA key pair file (read-only path + Browse button) — needed to sign.
			txtCaKeyPath = new TextBox
			{
				Font = new Font("Consolas", 10.25f),
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				PlaceholderText = "Choose a CA key-pair .txt file (e.g. ca_keypair_AB.txt)",
				ReadOnly = true,
				Dock = DockStyle.Fill,
				Margin = new Padding(0, 2, 0, 2)
			};
			btnBrowseCaKey = GhostButton("Browse…", 110);
			btnBrowseCaKey.Margin = new Padding(8, 0, 0, 0);

			var caKeyRow = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 2,
				RowCount = 1,
				BackColor = Color.Transparent,
				Margin = new Padding(0, 6, 0, 6)
			};
			caKeyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			caKeyRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			caKeyRow.Controls.Add(WrapInput(txtCaKeyPath), 0, 0);
			caKeyRow.Controls.Add(btnBrowseCaKey, 1, 0);

			txtCaIndex = MakeField("2 hex chars, e.g. AA", maxLength: 2);

			lblScheme      = MakeLabel("Scheme");
			lblRequestFile = MakeLabel("IPK Request");
			lblCaKeyPair   = MakeLabel("CA Key Pair");
			lblCaIndex     = MakeLabel("CA Index");

			int r = 0;
			layout.Controls.Add(lblScheme,      0, r); layout.Controls.Add(WrapInput(cboScheme),    1, r++);
			layout.Controls.Add(lblRequestFile, 0, r); layout.Controls.Add(requestRow,              1, r++);
			layout.Controls.Add(lblCaKeyPair,   0, r); layout.Controls.Add(caKeyRow,                1, r++);
			layout.Controls.Add(lblCaIndex,     0, r); layout.Controls.Add(WrapInput(txtCaIndex),   1, r++);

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
			btnSign  = PrimaryButton("Sign IPK", 140);
			btnClear = GhostButton("Clear", 90);
			buttonRow.Controls.Add(btnSign);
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
				Text = "SIGNING OUTPUT",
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
