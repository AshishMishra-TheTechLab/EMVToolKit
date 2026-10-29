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

		// Colours come from Theme under the names this screen already used.
		private static Color Canvas        => Theme.P.Canvas;
		private static Color CardBg        => Theme.P.Surface;
		private static Color BorderSubtle  => Theme.P.Line;
		private static Color Primary       => Theme.P.Accent;
		private static Color Danger        => Theme.P.FailBar;
		private static Color TextPrimary   => Theme.P.Ink;
		private static Color TextSecondary => Theme.P.InkMuted;
		private static Color LabelCaption  => Theme.P.InkFaint;
		private static Color InputBg       => Theme.P.SurfaceRaised;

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
			this.Font = UiFonts.Body;
			this.AutoScaleMode = AutoScaleMode.Dpi;
			this.Dock = DockStyle.Fill;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);

			// Left: form card.  Right: output card.
			var split = new SplitContainer
			{
				Dock = DockStyle.Fill,
				Orientation = Orientation.Vertical,
				BackColor = Canvas,
				SplitterWidth = 8,
				BorderStyle = BorderStyle.None
			};
			UiKit.ThemedSplit(split);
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

			btnGenerate = UiKit.PrimaryButton("Generate CA", 150, Glyph.Create, "Generate the CA key and certificate record");
			btnSave     = UiKit.GhostButton("Save Record…", 142, Glyph.Save, "Save the generated CA record");
			btnClear    = UiKit.GhostButton("Clear", 96, Glyph.Clear, "Clear the CA form", accent: UiKit.Danger);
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
				Font = UiFonts.Caption,
				ForeColor = LabelCaption,
				TextAlign = ContentAlignment.MiddleLeft,
				BackColor = Color.Transparent
			};

			txtOutput = new RichTextBox
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				Font = UiFonts.Mono,
				BackColor = Theme.P.SurfaceSunken,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				DetectUrls = false,
				WordWrap = false,
				ScrollBars = RichTextBoxScrollBars.Both
			};
			UiKit.Themed(txtOutput, c => { c.BackColor = Theme.P.SurfaceSunken; c.ForeColor = Theme.P.Ink; });   // single-colour text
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
			Font = UiFonts.BodyStrong,
			ForeColor = TextPrimary,
			TextAlign = ContentAlignment.MiddleLeft,
			BackColor = Color.Transparent,
			Padding = new Padding(0, 0, 10, 0)
		};

		private TextBox MakeField(string placeholder, int maxLength)
		{
			return new TextBox
			{
				Font = UiFonts.Mono,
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

		private Panel Bordered(Control inner, int padding) => UiKit.Sunken(inner, padding);

		private Panel MakeCard() => UiKit.Card();
	}
}
