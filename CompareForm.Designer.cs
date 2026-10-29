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

		// Colours come from Theme; these forward to it under the names the
		// screen already used.
		private static Color Canvas        => Theme.P.Canvas;
		private static Color CardBg        => Theme.P.Surface;
		private static Color BorderSubtle  => Theme.P.Line;
		private static Color Primary       => Theme.P.Accent;
		private static Color Success       => Theme.P.PassBar;
		private static Color Danger        => Theme.P.FailBar;
		private static Color TextPrimary   => Theme.P.Ink;
		private static Color TextSecondary => Theme.P.InkMuted;
		private static Color LabelCaption  => Theme.P.InkFaint;
		private static Color InputBg       => Theme.P.SurfaceRaised;
		private static Color ToolbarBg     => Theme.P.SurfaceRaised;

		private StatusStrip statusStrip;
		private ToolStripStatusLabel lblSummaryBar;
		private SplitContainer splitMain;

		private void InitializeComponent()
		{
			this.BackColor = Canvas;
			this.Font = UiFonts.Body;
			this.AutoScaleMode = AutoScaleMode.Dpi;
			this.Dock = DockStyle.Fill;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);

			// Status strip at bottom
			statusStrip = new StatusStrip
			{
				BackColor = Theme.P.StatusBg,
				SizingGrip = false,
				Padding = new Padding(Theme.S.Md, 2, Theme.S.Md, 2),
				Font = UiFonts.Micro
			};
			UiKit.Themed(statusStrip, c => c.BackColor = Theme.P.StatusBg);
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
			UiKit.ThemedSplit(splitMain);
			splitMain.Panel1.Padding = new Padding(0, 0, Theme.S.Xs, 0);
			splitMain.Panel2.Padding = new Padding(Theme.S.Xs, 0, 0, 0);
			UiKit.Themed(splitMain, c =>
			{
				c.BackColor = Theme.P.Canvas;
				splitMain.Panel1.BackColor = Theme.P.Canvas;
				splitMain.Panel2.BackColor = Theme.P.Canvas;
			});
			splitMain.Panel1.Controls.Add(BuildEditorPane("Source / reference",
				out txtLeft, out btnBrowseLeft, BtnBrowseLeft_Click));
			splitMain.Panel2.Controls.Add(BuildEditorPane("Target / compare",
				out txtRight, out btnBrowseRight, BtnBrowseRight_Click));

			// After both editors exist: their text and diff colours follow the theme.
			UiKit.Themed(this, _ => RecolorPanes());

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
				Padding = new Padding(0, 0, 0, Theme.S.Xs)
			};
			UiKit.Themed(root, c => c.BackColor = Theme.P.Canvas);
			root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			root.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S.Md + Theme.S.Sm * 2 + UiKit.ControlHeight));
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

		// ── EDITOR PANE ─────────────────────────────────────────────────
		private Control BuildEditorPane(string caption, out SyncedRichTextBox rtb,
										 out Button browseBtn, EventHandler browseHandler)
		{
			// The file name sits in the card header, where it belongs; Browse is
			// the only action, as an icon button beside it.
			browseBtn = UiKit.IconButton(Glyph.Open, "Choose a file to compare");
			var lblFileName = new Label
			{
				Text = "No file selected",
				Font = UiFonts.Micro,
				ForeColor = Theme.P.InkFaint,
				AutoSize = false,
				Width = 180,
				Height = 26,
				AutoEllipsis = true,
				TextAlign = ContentAlignment.MiddleRight,
				BackColor = Color.Transparent,
				Margin = new Padding(0, 2, Theme.S.Sm, 0)
			};
			UiKit.Themed(lblFileName, c => c.ForeColor = c.Tag == null ? Theme.P.InkFaint : Theme.P.Ink);

			var card = UiKit.SectionCard(caption, out var body, browseBtn, lblFileName);
			body.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);

			rtb = new SyncedRichTextBox
			{
				Dock = DockStyle.Fill,
				Font = UiFonts.Mono,
				ScrollBars = RichTextBoxScrollBars.Both,
				WordWrap = false,
				BorderStyle = BorderStyle.None,
				BackColor = Theme.P.SurfaceSunken,
				ForeColor = Theme.P.Ink
			};
			var editor = rtb;
			// No ForeColor here: on a RichTextBox it recolours every character and drops the diff colours.
			UiKit.Themed(rtb, c => c.BackColor = Theme.P.SurfaceSunken);
			body.Controls.Add(UiKit.Sunken(rtb));

			browseBtn.Click += (s, e) =>
			{
				browseHandler(s, e);
				if (editor.Tag is string path && !string.IsNullOrEmpty(path))
				{
					lblFileName.Text = System.IO.Path.GetFileName(path);
					lblFileName.Tag = path;      // marks the label as carrying a real file
					lblFileName.ForeColor = Theme.P.Ink;
				}
			};
			return card;
		}

		// ── ACTION BAR ──────────────────────────────────────────────────
		private Control BuildActionBar()
		{
			var card = UiKit.Card();
			card.Margin = new Padding(0, Theme.S.Md, 0, 0);

			var inner = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = false,
				BackColor = Color.Transparent,
				Padding = new Padding(Theme.S.Lg, Theme.S.Sm, Theme.S.Lg, Theme.S.Sm),
				AutoSize = false
			};

			// Primary blue like every other tab main action (was a one-off green).
			btnCompare = UiKit.PrimaryButton("Compare", 146, Glyph.Compare, "Compare the source and target data");
			btnCompare.Click += BtnCompare_Click;

			btnClear = UiKit.GhostButton("Clear All", 120, Glyph.Clear, "Clear both comparison panes", accent: Danger);
			btnClear.Click += BtnClear_Click;

			inner.Controls.Add(btnCompare);
			inner.Controls.Add(btnClear);
			// Legend: swatch + caption. These explain the highlight colours and are
			// not clickable, so they must not look like a third button style.
			inner.Controls.Add(UiKit.LegendItem("Added",    Theme.P.PassBg, Theme.P.PassBar));
			inner.Controls.Add(UiKit.LegendItem("Modified", Theme.P.WarnBg, Theme.P.WarnBar));
			inner.Controls.Add(UiKit.LegendItem("Removed",  Theme.P.FailBg, Theme.P.FailBar));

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
