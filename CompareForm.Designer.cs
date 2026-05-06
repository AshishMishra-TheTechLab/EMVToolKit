using System;
using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	partial class CompareForm
	{
		private System.ComponentModel.IContainer components = null;

		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null)) components.Dispose();
			base.Dispose(disposing);
		}

		// ── DESIGN TOKENS ───────────────────────────────────────────────
		private static readonly Color Canvas        = Color.FromArgb(244, 246, 250);
		private static readonly Color CardBg        = Color.White;
		private static readonly Color BorderSubtle  = Color.FromArgb(226, 231, 238);
		private static readonly Color Primary       = Color.FromArgb(14, 76, 146);
		private static readonly Color PrimaryHover  = Color.FromArgb(18, 92, 172);
		private static readonly Color PrimaryPress  = Color.FromArgb(10, 58, 112);
		private static readonly Color Success       = Color.FromArgb(27, 133, 79);
		private static readonly Color SuccessHover  = Color.FromArgb(32, 148, 88);
		private static readonly Color Danger        = Color.FromArgb(183, 69, 69);
		private static readonly Color TextPrimary   = Color.FromArgb(33, 41, 62);
		private static readonly Color TextSecondary = Color.FromArgb(107, 117, 132);
		private static readonly Color LabelCaption  = Color.FromArgb(140, 149, 165);
		private static readonly Color InputBg       = Color.FromArgb(250, 251, 253);
		private static readonly Color HeaderBg      = Color.FromArgb(14, 76, 146);
		private static readonly Color ToolbarBg     = Color.FromArgb(247, 249, 252);

		private StatusStrip statusStrip;
		private ToolStripStatusLabel lblSummaryBar;
		private SplitContainer splitMain;

		private void InitializeComponent()
		{
			this.BackColor = Canvas;
			this.Font = new Font("Segoe UI", 9.75f);
			this.AutoScaleMode = AutoScaleMode.Dpi;
			this.Dock = DockStyle.Fill;

			// Status strip at bottom
			statusStrip = new StatusStrip
			{
				BackColor = Color.White,
				SizingGrip = false,
				Padding = new Padding(12, 2, 12, 2),
				Font = new Font("Segoe UI", 9f)
			};
			lblSummaryBar = new ToolStripStatusLabel
			{
				Text = "No comparison run yet.",
				ForeColor = TextSecondary,
				Spring = true,
				TextAlign = ContentAlignment.MiddleLeft
			};
			statusStrip.Items.Add(lblSummaryBar);

			// Proxy so existing CompareForm.cs code that writes lblSummary.Text /
			// lblSummary.ForeColor keeps working (LabelProxy forwards to status bar).
			lblSummary = new LabelProxy(lblSummaryBar);

			// Split container between left / right editors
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
			splitMain.Panel1.Padding = new Padding(0, 0, 4, 0);
			splitMain.Panel2.Padding = new Padding(4, 0, 0, 0);
			splitMain.Panel1.Controls.Add(BuildEditorPane("SOURCE / REFERENCE",
				out txtLeft, out btnBrowseLeft, BtnBrowseLeft_Click));
			splitMain.Panel2.Controls.Add(BuildEditorPane("TARGET / COMPARE",
				out txtRight, out btnBrowseRight, BtnBrowseRight_Click));

			// Pair the syncing
			txtLeft.Peer = txtRight;
			txtRight.Peer = txtLeft;

			txtLeft.MouseClick += TxtLeft_MouseClick;
			txtRight.MouseClick += TxtRight_MouseClick;

			// Action bar (Compare | Clear | legend)
			var actionBar = BuildActionBar();

			// Root layout (no header — legend lives in the action bar)
			var root = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 2,
				BackColor = Canvas,
				Padding = new Padding(16, 12, 16, 10)
			};
			root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
			root.Controls.Add(splitMain, 0, 0);
			root.Controls.Add(actionBar, 0, 1);

			this.Controls.Add(root);
			this.Controls.Add(statusStrip);

			this.Load += (s, e) =>
			{
				try
				{
					splitMain.Panel1MinSize = 380;
					splitMain.Panel2MinSize = 380;
					splitMain.SplitterDistance = splitMain.Width / 2;
				}
				catch { }
			};
		}

		private Label MakeLegendChip(string text, Color bg, Color fg) => new Label
		{
			Text = text,
			AutoSize = false,
			Width = 84,
			Height = 26,
			Margin = new Padding(6, 8, 0, 0),
			TextAlign = ContentAlignment.MiddleCenter,
			BackColor = bg,
			ForeColor = fg,
			Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold)
		};

		// ── EDITOR PANE ─────────────────────────────────────────────────
		private Control BuildEditorPane(string caption, out SyncedRichTextBox rtb,
										 out Button browseBtn, EventHandler browseHandler)
		{
			var card = MakeCard();

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 3,
				BackColor = Color.Transparent
			};
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

			var lblCaption = new Label
			{
				Text = caption,
				Dock = DockStyle.Fill,
				Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = LabelCaption,
				TextAlign = ContentAlignment.MiddleLeft,
				Padding = new Padding(14, 0, 14, 0),
				BackColor = Color.Transparent
			};

			// toolbar
			var toolbar = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = ToolbarBg,
				Padding = new Padding(14, 8, 14, 8)
			};
			toolbar.Paint += (s, e) =>
			{
				using var pen = new Pen(BorderSubtle, 1);
				e.Graphics.DrawLine(pen, 0, toolbar.Height - 1, toolbar.Width, toolbar.Height - 1);
			};

			browseBtn = PrimaryButton("Browse File…", 130);
			browseBtn.Height = 34;
			browseBtn.Dock = DockStyle.Left;

			var lblFileName = new Label
			{
				Text = "No file selected",
				Font = new Font("Segoe UI", 9f, FontStyle.Italic),
				ForeColor = Color.FromArgb(140, 150, 165),
				AutoSize = false,
				TextAlign = ContentAlignment.MiddleLeft,
				Dock = DockStyle.Fill,
				Padding = new Padding(12, 0, 0, 0)
			};

			toolbar.Controls.Add(lblFileName);
			toolbar.Controls.Add(browseBtn);

			rtb = new SyncedRichTextBox
			{
				Dock = DockStyle.Fill,
				Font = new Font("Consolas", 10.25f),
				ScrollBars = RichTextBoxScrollBars.Both,
				WordWrap = false,
				BorderStyle = BorderStyle.None,
				BackColor = InputBg,
				ForeColor = TextPrimary
			};
			var editorWrap = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = InputBg,
				Padding = new Padding(12, 8, 12, 12)
			};
			editorWrap.Controls.Add(rtb);

			var rtbRef = rtb;
			browseBtn.Click += (s, e) =>
			{
				browseHandler(s, e);
				if (rtbRef.Tag is string path && !string.IsNullOrEmpty(path))
				{
					lblFileName.Text = System.IO.Path.GetFileName(path);
					lblFileName.ForeColor = TextPrimary;
					lblFileName.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
				}
			};

			layout.Controls.Add(lblCaption, 0, 0);
			layout.Controls.Add(toolbar, 0, 1);
			layout.Controls.Add(editorWrap, 0, 2);
			card.Controls.Add(layout);
			return card;
		}

		// ── ACTION BAR ──────────────────────────────────────────────────
		private Control BuildActionBar()
		{
			var card = MakeCard();
			card.Margin = new Padding(0, 12, 0, 0);

			var inner = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = false,
				BackColor = Color.Transparent,
				Padding = new Padding(14, 10, 14, 10),
				AutoSize = false
			};

			btnCompare = SuccessButton("Compare", 140);
			btnCompare.Click += BtnCompare_Click;

			btnClear = GhostButton("Clear All", 110, Danger);
			btnClear.Click += BtnClear_Click;

			inner.Controls.Add(btnCompare);
			inner.Controls.Add(btnClear);
			inner.Controls.Add(MakeLegendChip("Added",    Color.FromArgb(209, 242, 220), Color.FromArgb(20, 110, 50)));
			inner.Controls.Add(MakeLegendChip("Modified", Color.FromArgb(255, 243, 205), Color.FromArgb(130, 80, 0)));
			inner.Controls.Add(MakeLegendChip("Removed",  Color.FromArgb(252, 215, 215), Color.FromArgb(160, 30, 30)));

			card.Controls.Add(inner);
			return card;
		}

		// ── HELPERS ─────────────────────────────────────────────────────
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
				Height = 36,
				FlatStyle = FlatStyle.Flat,
				BackColor = Primary,
				ForeColor = Color.White,
				Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 8, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 0;
			btn.FlatAppearance.MouseOverBackColor = PrimaryHover;
			btn.FlatAppearance.MouseDownBackColor = PrimaryPress;
			return btn;
		}

		private Button SuccessButton(string text, int width)
		{
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = 40,
				FlatStyle = FlatStyle.Flat,
				BackColor = Success,
				ForeColor = Color.White,
				Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 10, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 0;
			btn.FlatAppearance.MouseOverBackColor = SuccessHover;
			btn.FlatAppearance.MouseDownBackColor = Color.FromArgb(20, 110, 65);
			return btn;
		}

		private Button GhostButton(string text, int width, Color? accent = null)
		{
			var c = accent ?? Primary;
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = 40,
				FlatStyle = FlatStyle.Flat,
				BackColor = Color.White,
				ForeColor = c,
				Font = new Font("Segoe UI Semibold", 9.75f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 10, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 1;
			btn.FlatAppearance.BorderColor = Color.FromArgb(210, 218, 228);
			btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 252);
			btn.FlatAppearance.MouseDownBackColor = Color.FromArgb(232, 238, 246);
			btn.MouseEnter += (s, e) => btn.FlatAppearance.BorderColor = c;
			btn.MouseLeave += (s, e) => btn.FlatAppearance.BorderColor = Color.FromArgb(210, 218, 228);
			return btn;
		}

		// ── PROXY LABEL ─────────────────────────────────────────────────
		// Forwards Text/ForeColor writes to the status-bar label so existing
		// CompareForm.cs code (which uses lblSummary.Text / ForeColor) keeps working.
		private sealed class LabelProxy : Label
		{
			private readonly ToolStripStatusLabel _target;
			public LabelProxy(ToolStripStatusLabel target)
			{
				_target = target;
				Visible = false;
			}
			public override string Text
			{
				get => _target?.Text ?? string.Empty;
				set { if (_target != null) _target.Text = value; }
			}
			public override Color ForeColor
			{
				get => _target?.ForeColor ?? SystemColors.ControlText;
				set { if (_target != null) _target.ForeColor = value; }
			}
		}
	}
}
