using System.Text;

namespace TLV_Parser
{
    partial class Form1
    {
        /// <summary>
        ///  Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        ///  Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

		#region Windows Form Designer generated code

		private void InitializeComponent()
		{
			this.Text = "EMV TLV Parser";
			this.WindowState = FormWindowState.Maximized;
			this.MinimumSize = new System.Drawing.Size(900, 650);
			this.FormBorderStyle = FormBorderStyle.Sizable;
			this.MaximizeBox = true;
			this.StartPosition = FormStartPosition.CenterScreen;
			this.BackColor = Color.FromArgb(245, 247, 250);
			this.Font = new Font("Segoe UI", 10f);

			// ── OUTER PADDING ────────────────────────────────────────────────
			var outerPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 14) };

			// ── MAIN TABLE ───────────────────────────────────────────────────
			var tableLayout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 5,
				BackColor = Color.Transparent
			};
			tableLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));   // input label
			tableLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 28));    // input box
			tableLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));   // buttons
			tableLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));   // output label
			tableLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 72));    // output box

			// ── HELPER: section label ────────────────────────────────────────
			Label MakeSectionLabel(string text)
			{
				return new Label
				{
					Text = text,
					AutoSize = false,
					Dock = DockStyle.Fill,
					Font = new Font("Segoe UI", 10f, FontStyle.Bold),
					ForeColor = Color.FromArgb(80, 100, 130),
					TextAlign = ContentAlignment.BottomLeft,
					Padding = new Padding(2, 0, 0, 4),
					BackColor = Color.Transparent
				};
			}

			// ── INPUT LABEL ──────────────────────────────────────────────────
			var lblInput = MakeSectionLabel("▸  INPUT  —  paste hex EMV data or browse a file");

			// ── INPUT TEXTBOX ────────────────────────────────────────────────
			txtInput = new TextBox
			{
				Multiline = true,
				ScrollBars = ScrollBars.Vertical,
				AcceptsReturn = true,
				AcceptsTab = true,
				Dock = DockStyle.Fill,
				Font = new Font("Segoe UI", 10.5f),
				BackColor = Color.White,
				ForeColor = Color.FromArgb(30, 35, 45),
				BorderStyle = BorderStyle.None,
				Margin = new Padding(0, 0, 0, 6)
			};
			var inputWrap = WrapInBorder(txtInput, Color.FromArgb(210, 218, 228));

			// ── BUTTON BAR ───────────────────────────────────────────────────
			var pnlButtons = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = false,
				BackColor = Color.Transparent,
				Padding = new Padding(0, 8, 0, 8)
			};

			// primary
			btnParse = MakeButton("⚡  Parse", Color.FromArgb(232, 108, 32), Color.White, bold: true, width: 130); // orange
			Button btnBrowse = MakeButton("📂  Browse", Color.FromArgb(15, 118, 110), Color.White, bold: true, width: 125); // teal
			//btnParse = MakeButton("⚡  Parse", Color.FromArgb(34, 163, 105), Color.White, bold: true, width: 110); // green
			//Button btnBrowse = MakeButton("📂  Browse", Color.FromArgb(58, 120, 210), Color.White, bold: true, width: 110); // blue
			Button btnOpenDecoder = MakeButton("🔍  Compare", Color.FromArgb(78, 60, 180), Color.White, bold: true, width: 110); // indigo
			Button btnCopy = MakeButton("📋  Copy", Color.FromArgb(30, 100, 200), Color.White, bold: true, width: 110); // steel blue
			btnSave = MakeButton("💾  Save", Color.FromArgb(20, 130, 70), Color.White, bold: true, width: 110); // forest green
			btnClear = MakeButton("🗑  Clear", Color.FromArgb(190, 45, 45), Color.White, bold: true, width: 110); // red		

			btnBrowse.Click += BtnBrowse_Click;
			btnParse.Click += BtnParse_Click;
			btnClear.Click += BtnClear_Click;
			btnSave.Click += BtnSave_Click;
			btnCopy.Click += BtnCopy_Click;
			btnOpenDecoder.Click += BtnOpenDecoder_Click;

			// status label
			lblStatus = new Label
			{
				Text = "●  Ready",
				Font = new Font("Segoe UI", 12f, FontStyle.Bold),
				ForeColor = Color.FromArgb(34, 163, 105),
				AutoSize = false,
				Width = 300,
				Height = 44,
				Margin = new Padding(14, 0, 0, 0),
				TextAlign = ContentAlignment.MiddleLeft,
				BackColor = Color.Transparent
			};

			pnlButtons.Controls.AddRange(new Control[]
			{
		btnParse, btnBrowse, btnCopy, btnSave, btnClear, btnOpenDecoder, lblStatus
			});

			// ── OUTPUT LABEL ─────────────────────────────────────────────────
			var lblOutput = MakeSectionLabel("▸  PARSED OUTPUT");

			// ── OUTPUT RICHTEXTBOX ───────────────────────────────────────────
			txtOutput = new RichTextBox
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				Font = new Font("Bookman Old Style", 12f, FontStyle.Bold),
				BackColor = Color.White,
				ForeColor = Color.FromArgb(30, 35, 45),
				BorderStyle = BorderStyle.None,
				DetectUrls = false,
				WordWrap = false,
				ScrollBars = RichTextBoxScrollBars.Both,
				Margin = new Padding(0)
			};
			var outputWrap = WrapInBorder(txtOutput, Color.FromArgb(210, 218, 228));

			// ── ASSEMBLE ─────────────────────────────────────────────────────
			tableLayout.Controls.Add(lblInput, 0, 0);
			tableLayout.Controls.Add(inputWrap, 0, 1);
			tableLayout.Controls.Add(pnlButtons, 0, 2);
			tableLayout.Controls.Add(lblOutput, 0, 3);
			tableLayout.Controls.Add(outputWrap, 0, 4);

			outerPad.Controls.Add(tableLayout);
			this.Controls.Add(outerPad);
		}

		// ── HELPER: wrap control in a 1px painted border ─────────────────────
		private Panel WrapInBorder(Control inner, Color borderColor)
		{
			var wrap = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = inner.BackColor,
				Padding = new Padding(1),
				Margin = new Padding(0, 0, 0, 6)
			};
			wrap.Paint += (s, e) =>
			{
				using var pen = new Pen(borderColor, 1);
				e.Graphics.DrawRectangle(pen, 0, 0, wrap.Width - 1, wrap.Height - 1);
			};
			inner.Dock = DockStyle.Fill;
			wrap.Controls.Add(inner);
			return wrap;
		}

		// ── HELPER: build a flat styled button ───────────────────────────────
		private Button MakeButton(string text, Color bg, Color fg, bool bold = false, int width = 120)
		{
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = 44,
				FlatStyle = FlatStyle.Flat,
				BackColor = bg,
				ForeColor = fg,
				Font = new Font("Segoe UI", 10f, bold ? FontStyle.Bold : FontStyle.Regular),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 8, 0)
			};
			btn.FlatAppearance.BorderSize = 1;
			btn.FlatAppearance.BorderColor = Color.FromArgb(200, 210, 220);

			btn.MouseEnter += (s, e) =>
			{
				btn.BackColor = ControlPaint.Dark(bg, 0.08f);
				btn.FlatAppearance.BorderColor = ControlPaint.Dark(bg, 0.15f);
			};
			btn.MouseLeave += (s, e) =>
			{
				btn.BackColor = bg;
				btn.FlatAppearance.BorderColor = Color.FromArgb(200, 210, 220);
			};

			return btn;
		}

		// ── HELPER: wrap a control in a 1px coloured border panel ────────────
		//private Panel WrapInBorder(Control inner, Color borderColor)
		//{
		//	var wrap = new Panel
		//	{
		//		Dock = DockStyle.Fill,
		//		BackColor = inner.BackColor,
		//		Padding = new Padding(1),
		//		Margin = new Padding(0, 0, 0, 6)
		//	};
		//	wrap.Paint += (s, e) =>
		//	{
		//		using var pen = new Pen(borderColor, 1);
		//		e.Graphics.DrawRectangle(pen, 0, 0, wrap.Width - 1, wrap.Height - 1);
		//	};
		//	inner.Dock = DockStyle.Fill;
		//	wrap.Controls.Add(inner);
		//	return wrap;
		//}

		// ── HELPER: build a styled flat button ───────────────────────────────
		//private Button MakeButton(string text, Color bg, Color fg,
		//						   bool bold = false, int width = 120)
		//{
		//	var btn = new Button
		//	{
		//		Text = text,
		//		Width = width,
		//		Height = 44,
		//		FlatStyle = FlatStyle.Flat,
		//		BackColor = bg,
		//		ForeColor = fg,
		//		Font = new Font("Segoe UI", 9.5f, bold ? FontStyle.Bold : FontStyle.Regular),
		//		Cursor = Cursors.Hand,
		//		TextAlign = ContentAlignment.MiddleCenter,
		//		Margin = new Padding(0, 0, 8, 0)
		//	};
		//	btn.FlatAppearance.BorderSize = 1;
		//	btn.FlatAppearance.BorderColor = Color.FromArgb(60, 80, 120);

		//	// hover — lighten background slightly
		//	btn.MouseEnter += (s, e) =>
		//	{
		//		btn.BackColor = ControlPaint.Light(bg, 0.15f);
		//		btn.FlatAppearance.BorderColor = Color.FromArgb(100, 140, 220);
		//	};
		//	btn.MouseLeave += (s, e) =>
		//	{
		//		btn.BackColor = bg;
		//		btn.FlatAppearance.BorderColor = Color.FromArgb(60, 80, 120);
		//	};

		//	return btn;
		//}
		//private void InitializeComponent()
		//{
		//	this.Text = "EMV TLV Parser";

		//	// Open in Full Screen by default
		//	this.WindowState = FormWindowState.Maximized;
		//	this.MinimumSize = new System.Drawing.Size(900, 650);
		//	this.FormBorderStyle = FormBorderStyle.Sizable;
		//	this.MaximizeBox = true;
		//	this.StartPosition = FormStartPosition.CenterScreen;

		//	// Main responsive layout
		//	var tableLayout = new TableLayoutPanel
		//	{
		//		Dock = DockStyle.Fill,
		//		ColumnCount = 1,
		//		RowCount = 5,                    // Increased to 5 rows for better control
		//		Padding = new Padding(15)
		//	};

		//	// Row Heights
		//	tableLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));   // Input Label
		//	tableLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));    // Input TextBox
		//	tableLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));   // Buttons
		//	tableLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));   // Output Label
		//	tableLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 68));    // Output RichTextBox

		//	// 1. Input Label - Bigger & Bolder
		//	var lblInput = new Label
		//	{
		//		Text = "Enter EMV Data:",
		//		AutoSize = true,
		//		Font = new System.Drawing.Font("Segoe UI", 12f, FontStyle.Bold),
		//		Anchor = AnchorStyles.Left | AnchorStyles.Bottom
		//	};

		//	// 2. Input TextBox
		//	txtInput = new TextBox
		//	{
		//		Multiline = true,
		//		ScrollBars = ScrollBars.Vertical,
		//		AcceptsReturn = true,
		//		AcceptsTab = true,
		//		Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
		//		Font = new System.Drawing.Font("Consolas", 10.5f)
		//	};

		//	// 3. Buttons Panel
		//	var pnlButtons = new FlowLayoutPanel
		//	{
		//		FlowDirection = FlowDirection.LeftToRight,
		//		AutoSize = true,
		//		Anchor = AnchorStyles.Left | AnchorStyles.Right,
		//		Height = 52,
		//		Margin = new Padding(0, 8, 0, 0)
		//	};

		//	// Browse Button
		//	Button btnBrowse = new Button
		//	{
		//		Text = "📂  Browse File",
		//		Size = new System.Drawing.Size(135, 40),
		//		Font = new System.Drawing.Font("Segoe UI", 10f, FontStyle.Bold)
		//	};
		//	btnBrowse.Click += BtnBrowse_Click;

		//	// Parse Button
		//	btnParse = new Button
		//	{
		//		Text = "Parse EMV Data",
		//		Size = new System.Drawing.Size(150, 40),
		//		Font = new System.Drawing.Font("Segoe UI", 10f, FontStyle.Bold)
		//	};
		//	btnParse.Click += BtnParse_Click;

		//	// Clear Button
		//	btnClear = new Button
		//	{
		//		Text = "Clear",
		//		Size = new System.Drawing.Size(115, 40),
		//		Font = new System.Drawing.Font("Segoe UI", 10f, FontStyle.Bold)
		//	};
		//	btnClear.Click += BtnClear_Click;

		//	// Save Button
		//	btnSave = new Button
		//	{
		//		Text = "Save Output",
		//		Size = new System.Drawing.Size(140, 40),
		//		Font = new System.Drawing.Font("Segoe UI", 10f, FontStyle.Bold)
		//	};
		//	btnSave.Click += BtnSave_Click;

		//	// Copy Button
		//	Button btnCopy = new Button
		//	{
		//		Text = "Copy Output",
		//		Size = new System.Drawing.Size(140, 40),
		//		Font = new System.Drawing.Font("Segoe UI", 10f, FontStyle.Bold)
		//	};
		//	btnCopy.Click += BtnCopy_Click;

		//	// Open Decoder Button (Last)
		//	Button btnOpenDecoder = new Button
		//	{
		//		Text = "Open Decoder",
		//		Size = new System.Drawing.Size(145, 40),
		//		Font = new System.Drawing.Font("Segoe UI", 10f, FontStyle.Bold),
		//		BackColor = System.Drawing.Color.LightSteelBlue
		//	};
		//	btnOpenDecoder.Click += BtnOpenDecoder_Click;

		//	// Status Label - Bigger & Bolder
		//	lblStatus = new Label
		//	{
		//		Text = "Ready",
		//		ForeColor = System.Drawing.Color.DarkGreen,
		//		AutoSize = true,
		//		Font = new System.Drawing.Font("Segoe UI", 12f, FontStyle.Bold),
		//		Margin = new Padding(25, 12, 0, 0)
		//	};

		//	pnlButtons.Controls.AddRange(new Control[]
		//	{
		//btnBrowse, btnParse, btnClear, btnSave, btnCopy, btnOpenDecoder, lblStatus
		//	});

		//	// 4. Output Label - Now properly placed above txtOutput
		//	var lblOutput = new Label
		//	{
		//		Text = "Parsed Output:",
		//		AutoSize = true,
		//		Font = new System.Drawing.Font("Segoe UI", 12f, FontStyle.Bold),   // Size 12 + Bold
		//		Anchor = AnchorStyles.Left | AnchorStyles.Bottom
		//	};

		//	// 5. Output RichTextBox
		//	txtOutput = new RichTextBox
		//	{
		//		Multiline = true,
		//		ScrollBars = RichTextBoxScrollBars.Vertical,
		//		ReadOnly = true,
		//		Font = new System.Drawing.Font("Consolas", 11.75f, FontStyle.Bold),
		//		BackColor = System.Drawing.Color.FromArgb(245, 245, 250),
		//		Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
		//		Margin = new Padding(0, 8, 0, 0),
		//		DetectUrls = false,
		//		WordWrap = false
		//	};

		//	// Add controls to TableLayoutPanel in correct order
		//	tableLayout.Controls.Add(lblInput, 0, 0);
		//	tableLayout.Controls.Add(txtInput, 0, 1);
		//	tableLayout.Controls.Add(pnlButtons, 0, 2);
		//	tableLayout.Controls.Add(lblOutput, 0, 3);     // ← Output Label (Row 3)
		//	tableLayout.Controls.Add(txtOutput, 0, 4);     // ← Output RichTextBox (Row 4)

		//	this.Controls.Add(tableLayout);
		//}
		#endregion

		private Button Parse;
	}
}
