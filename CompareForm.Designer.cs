namespace TLV_Parser
{
	partial class CompareForm
	{
		/// <summary>
		/// Required designer variable.
		/// </summary>
		private System.ComponentModel.IContainer components = null;

		/// <summary>
		/// Clean up any resources being used.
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

		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>


		private void InitializeComponent()
		{
			this.Text = "EMV Data Compare Tool";
			this.WindowState = FormWindowState.Maximized;
			this.MinimumSize = new Size(1100, 750);
			this.BackColor = Color.FromArgb(245, 247, 250);
			this.Font = new System.Drawing.Font("Segoe UI", 10f);

			var outerPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 14) };

			var table = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 2,
				RowCount = 3,
				BackColor = Color.Transparent,
				CellBorderStyle = TableLayoutPanelCellBorderStyle.None
			};
			table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
			table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
			table.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
			table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			table.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));

			// ── COLUMN HEADERS ───────────────────────────────────────────
			var lblLeft = new Label
			{
				Text = "⬤  Source / Reference",
				Dock = DockStyle.Fill,
				Font = new Font("Segoe UI", 9f, FontStyle.Bold),
				ForeColor = Color.FromArgb(80, 100, 130),
				TextAlign = ContentAlignment.MiddleLeft,
				Padding = new Padding(4, 0, 0, 0)
			};
			var lblRight = new Label
			{
				Text = "⬤  Target / Compare",
				Dock = DockStyle.Fill,
				Font = new Font("Segoe UI", 9f, FontStyle.Bold),
				ForeColor = Color.FromArgb(80, 100, 130),
				TextAlign = ContentAlignment.MiddleLeft,
				Padding = new Padding(10, 0, 0, 0)
			};

			// ── EDITOR CARD BUILDER ──────────────────────────────────────
			Panel BuildEditorCard(out SyncedRichTextBox rtb, out Button browseBtn,
								  System.EventHandler browseHandler, bool rightSide = false)
			{
				var card = new Panel
				{
					Dock = DockStyle.Fill,
					BackColor = Color.White,
					Margin = rightSide ? new Padding(6, 0, 0, 0) : new Padding(0, 0, 6, 0)
				};
				card.Paint += (s, e) =>
				{
					using var pen = new System.Drawing.Pen(Color.FromArgb(210, 218, 228), 1);
					e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
				};

				var toolbar = new Panel
				{
					Dock = DockStyle.Top,
					Height = 46,
					BackColor = Color.FromArgb(250, 251, 253),
					Padding = new Padding(8, 7, 8, 7)
				};
				toolbar.Paint += (s, e) =>
				{
					using var pen = new System.Drawing.Pen(Color.FromArgb(220, 225, 232), 1);
					e.Graphics.DrawLine(pen, 0, toolbar.Height - 1, toolbar.Width, toolbar.Height - 1);
				};

				browseBtn = new Button
				{
					Text = "📂  Browse File",
					Font = new Font("Segoe UI", 11f, FontStyle.Bold),
					ForeColor = Color.White,
					BackColor = Color.FromArgb(58, 120, 210),
					FlatStyle = FlatStyle.Flat,
					Height = 32,
					Width = 148,
					Left = 0,
					Top = (toolbar.Height - 32) / 2,
					Cursor = Cursors.Hand,
					TextAlign = ContentAlignment.MiddleCenter
				};
				browseBtn.FlatAppearance.BorderSize = 0;
				browseBtn.FlatAppearance.MouseOverBackColor = Color.FromArgb(42, 98, 185);
				browseBtn.FlatAppearance.MouseDownBackColor = Color.FromArgb(30, 78, 160);

				var lblFileName = new Label
				{
					Text = "No file selected",
					Font = new Font("Segoe UI", 10f, FontStyle.Italic),
					ForeColor = Color.FromArgb(140, 150, 165),
					AutoSize = false,
					TextAlign = ContentAlignment.MiddleLeft,
					Height = 32,
					Width = 340,
					Left = browseBtn.Right + 10,
					Top = browseBtn.Top
				};

				// ── Use SyncedRichTextBox instead of RichTextBox ──────────
				rtb = new SyncedRichTextBox
				{
					Dock = DockStyle.Fill,
					Font = new Font("Consolas", 10.5f),
					ScrollBars = RichTextBoxScrollBars.Both,
					WordWrap = false,
					BorderStyle = BorderStyle.None,
					BackColor = Color.White,
					ForeColor = Color.FromArgb(30, 35, 45),
					Padding = new Padding(6)
				};

				var rtbRef = rtb;
				browseBtn.Click += (s, e) =>
				{
					browseHandler(s, e);
					if (rtbRef.Tag is string path && !string.IsNullOrEmpty(path))
					{
						lblFileName.Text = System.IO.Path.GetFileName(path);
						lblFileName.ForeColor = Color.FromArgb(50, 80, 120);
						lblFileName.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
					}
				};

				toolbar.Controls.Add(browseBtn);
				toolbar.Controls.Add(lblFileName);
				card.Controls.Add(rtbRef);
				card.Controls.Add(toolbar);
				return card;
			}

			var leftCard = BuildEditorCard(out txtLeft, out btnBrowseLeft, BtnBrowseLeft_Click, rightSide: false);
			var rightCard = BuildEditorCard(out txtRight, out btnBrowseRight, BtnBrowseRight_Click, rightSide: true);

			// ── PAIR THE TWO BOXES ───────────────────────────────────────
			txtLeft.Peer = txtRight;
			txtRight.Peer = txtLeft;

			// ── ACTION BAR ───────────────────────────────────────────────
			var actionFlow = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				BackColor = Color.Transparent,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = false,
				Padding = new Padding(0, 10, 0, 10),
				AutoSize = false
			};

			btnCompare = new Button
			{
				Text = "⚡  Compare",
				Font = new Font("Segoe UI", 11f, FontStyle.Bold),
				ForeColor = Color.White,
				BackColor = Color.FromArgb(34, 163, 105),
				FlatStyle = FlatStyle.Flat,
				Height = 44,
				Width = 180,
				Margin = new Padding(0, 0, 10, 0),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter
			};
			btnCompare.FlatAppearance.BorderSize = 0;
			btnCompare.FlatAppearance.MouseOverBackColor = Color.FromArgb(24, 140, 88);
			btnCompare.FlatAppearance.MouseDownBackColor = Color.FromArgb(16, 115, 70);
			btnCompare.Click += BtnCompare_Click;

			btnClear = new Button
			{
				Text = "🗑  Clear All",
				Font = new Font("Segoe UI", 11f, FontStyle.Bold),
				ForeColor = Color.FromArgb(80, 90, 110),
				BackColor = Color.White,
				FlatStyle = FlatStyle.Flat,
				Height = 44,
				Width = 140,
				Margin = new Padding(0, 0, 18, 0),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter
			};
			btnClear.FlatAppearance.BorderColor = Color.FromArgb(200, 210, 220);
			btnClear.FlatAppearance.BorderSize = 1;
			btnClear.FlatAppearance.MouseOverBackColor = Color.FromArgb(242, 244, 248);
			btnClear.Click += BtnClear_Click;

			lblSummary = new Label
			{
				Text = "No comparison run yet.",
				Font = new Font("Segoe UI", 9.5f),
				ForeColor = Color.FromArgb(120, 130, 148),
				AutoSize = false,
				Width = 600,
				Height = 44,
				Margin = new Padding(0),
				TextAlign = ContentAlignment.MiddleLeft
			};

			actionFlow.Controls.Add(btnCompare);
			actionFlow.Controls.Add(btnClear);
			actionFlow.Controls.Add(lblSummary);

			// ── ASSEMBLE ─────────────────────────────────────────────────
			table.Controls.Add(lblLeft, 0, 0);
			table.Controls.Add(lblRight, 1, 0);
			table.Controls.Add(leftCard, 0, 1);
			table.Controls.Add(rightCard, 1, 1);
			table.Controls.Add(actionFlow, 0, 2);
			table.SetColumnSpan(actionFlow, 2);

			// ── Wire click-to-navigate ────────────────────────────────────
			txtLeft.MouseClick += TxtLeft_MouseClick;
			txtRight.MouseClick += TxtRight_MouseClick;

			outerPad.Controls.Add(table);
			this.Controls.Add(outerPad);
		}

		#endregion
	}
}