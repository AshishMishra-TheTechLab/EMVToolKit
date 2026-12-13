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

		// Colours come from Theme under the names this screen already used.
		private static Color Canvas        => Theme.P.Canvas;
		private static Color CardBg        => Theme.P.Surface;
		private static Color BorderSubtle  => Theme.P.Line;
		private static Color Primary       => Theme.P.Accent;
		private static Color TextPrimary   => Theme.P.Ink;
		private static Color LabelCaption  => Theme.P.InkFaint;
		private static Color InputBg       => Theme.P.SurfaceRaised;

		// ── Controls ────────────────────────────────────────────────────
		private TextBox txtPan;
		private TextBox txtPanSeq;
		private TextBox txtImkKey;
		private TextBox txt8000Data;
		private Button  btnValidate;
		private Button  btnGenerate;
		private Button  btnClear;
		private RichTextBox txtResult;
		private Label lblPan, lblPanSeq, lblImkKey, lbl8000Data;

		private void InitializeComponent()
		{
			this.BackColor = Canvas;
			this.Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);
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
				"Check that DGI 8000 key data was derived from the expected IMK, or generate it.");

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
			KeyFieldCheck.Attach(txtImkKey, lblImkKey);

			UiKit.AddRow(stack, UiKit.TwoColumns(
				UiKit.FieldBlock(lblPan, UiKit.InputShell(txtPan), "Test PANs only."),
				UiKit.FieldBlock(lblPanSeq, UiKit.InputShell(txtPanSeq), "2 digits."),
				leftPercent: 64f));
			UiKit.AddRow(stack, UiKit.FieldBlock(lblImkKey, UiKit.InputShell(txtImkKey),
				"Double or triple length issuer master key, in hex."));
			UiKit.AddRow(stack, UiKit.FieldBlock(lbl8000Data, UiKit.InputShell(txt8000Data, height: 84),
				"The UDK derivation output from DGI 8000. Not needed to generate."));

			UiKit.AddRow(stack, UiKit.Divider());

			btnValidate = UiKit.PrimaryButton("Validate Data", 160, Glyph.Check, "Validate the entered data");
			btnGenerate = UiKit.GhostButton("Generate 8000", 150, Glyph.Create, "Generate DGI 8000 data from PAN, PAN sequence and IMK");
			btnClear    = UiKit.GhostButton("Clear", 96, Glyph.Clear, "Clear the validation form", accent: UiKit.Danger);
			UiKit.AddRow(stack, UiKit.ButtonRow(btnValidate, btnGenerate, btnClear));

			return card;
		}

		// ── RIGHT: output card ──────────────────────────────────────────
		private Control BuildOutputCard()
		{
			var card = UiKit.SectionCard("Validation result", out var body);
			body.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);

			txtResult = new RichTextBox
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				Font = UiFonts.Mono,
				BackColor = Theme.P.SurfaceSunken,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				DetectUrls = false,
				WordWrap = true,
				ScrollBars = RichTextBoxScrollBars.Vertical
			};
			// No ForeColor: on a RichTextBox it recolours every character. Validation only reads
			// the fields, so re-running it redraws the result in the new palette.
			UiKit.Themed(txtResult, c => { c.BackColor = Theme.P.SurfaceSunken; if (c.Text.Length > 0) RerunLast(); });
			body.Controls.Add(UiKit.Sunken(txtResult));
			return card;
		}

		// ── UI helpers ──────────────────────────────────────────────────
		private Label MakeLabel(string text)
		{
			var lbl = UiKit.FieldLabel(text);
			lbl.AutoSize = false;
			lbl.Dock = DockStyle.Fill;
			lbl.TextAlign = ContentAlignment.MiddleLeft;
			lbl.Padding = new Padding(0, 0, Theme.S.Md, 0);
			return lbl;
		}

		private TextBox MakeField(string placeholder, int maxLength)
		{
			var tb = UiKit.Field(placeholder, maxLength);
			tb.Dock = DockStyle.Fill;
			tb.Margin = new Padding(0, 2, 0, 2);
			return tb;
		}

		private Panel WrapInput(Control inner)
		{
			var wrap = UiKit.Sunken(inner, Theme.S.Sm);
			wrap.Margin = new Padding(0, Theme.S.Xs + 2, 0, Theme.S.Xs + 2);
			return wrap;
		}

		private Panel Bordered(Control inner, int padding) => UiKit.Sunken(inner, padding);

		private Panel MakeCard() => UiKit.Card();
	}
}
