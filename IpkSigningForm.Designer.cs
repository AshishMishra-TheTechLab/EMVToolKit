using System;
using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	// Layout only. Every visual piece comes from UiKit, so this tab cannot
	// drift from the others; there are no private copies of the helpers here.
	//
	// The left card has two modes that share the output pane:
	//   Create request  — generate an issuer key pair and its self-signed request
	//   Sign request    — sign a request with a CA key pair (the original tab)
	partial class IpkSigningForm
	{
		private System.ComponentModel.IContainer components = null;
		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null)) components.Dispose();
			base.Dispose(disposing);
		}

		// ── Controls: sign mode ─────────────────────────────────────────
		private ComboBox cboScheme;
		private TextBox  txtRequestPath;
		private TextBox  txtCaKeyPath;
		private TextBox  txtCaIndex;
		private Button   btnBrowse;
		private Button   btnBrowseCaKey;
		private Button   btnSign;
		private Button   btnClear;
		private Label lblScheme, lblRequestFile, lblCaKeyPair, lblCaIndex;
		private LinkLabel lblSavedPath;

		// ── Controls: create mode ───────────────────────────────────────
		private ComboBox cboCreateScheme;
		private ComboBox cboExponent;
		private TextBox  txtCreateRid;
		private TextBox  txtBin;
		private TextBox  txtCreateExpiry;
		private TextBox  txtIpkLength;
		private TextBox  txtCreateCaIndex;
		private TextBox  txtTracking;
		private TextBox  txtServiceId;
		private Button   btnCreate;
		private Button   btnExport;
		private Button   btnCreateClear;
		private Label lblCreateScheme, lblCreateRid, lblBin, lblCreateExpiry, lblIpkLength,
					  lblExponent, lblCreateCaIndex, lblTracking, lblServiceId;
		private LinkLabel lblCreateSavedPath;

		// ── Shared ──────────────────────────────────────────────────────
		private RichTextBox txtOutput;
		private TableLayoutPanel createStack, signStack;
		private Action<int> selectMode;
		private ToolTip pathTips;

		private void InitializeComponent()
		{
			components = new System.ComponentModel.Container();
			pathTips = new ToolTip(components);

			this.BackColor = UiKit.Canvas;
			this.Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);
			this.AutoScaleMode = AutoScaleMode.Dpi;
			this.Dock = DockStyle.Fill;

			// Left: form card.  Right: output card.
			var split = new SplitContainer
			{
				Dock = DockStyle.Fill,
				Orientation = Orientation.Vertical,
				BackColor = UiKit.Canvas,
				SplitterWidth = 8,
				BorderStyle = BorderStyle.None
			};
			split.Panel1.BackColor = UiKit.Canvas;
			split.Panel2.BackColor = UiKit.Canvas;
			split.Panel1.Padding = new Padding(0, 0, 4, 0);
			split.Panel2.Padding = new Padding(4, 0, 0, 0);
			split.Panel1.Controls.Add(BuildFormCard());
			split.Panel2.Controls.Add(UiKit.OutputCard("OUTPUT", out txtOutput));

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
			var card = UiKit.Card();
			var stack = UiKit.FormStack(card);

			UiKit.AddRow(stack, new Label
			{
				Text = "ISSUER PUBLIC KEY",
				AutoSize = true,
				Font = UiFonts.Caption,
				ForeColor = UiKit.LabelCaption,
				Margin = new Padding(0, 0, 0, 10)
			});

			createStack = BuildCreateStack();
			signStack = BuildSignStack();

			// Create comes first because it is the first step of the process.
			UiKit.AddRow(stack, UiKit.Segmented(
				new[] { "Create request", "Sign request" },
				index =>
				{
					createStack.Visible = index == 0;
					signStack.Visible = index == 1;
				},
				out selectMode));

			UiKit.AddRow(stack, createStack);
			UiKit.AddRow(stack, signStack);
			signStack.Visible = false;

			return card;
		}

		// ── CREATE MODE ─────────────────────────────────────────────────
		// Placeholders carry the format rules so the nine inputs fit without
		// scrolling; fields that do not apply to the chosen scheme are dimmed.
		private TableLayoutPanel BuildCreateStack()
		{
			var s = UiKit.SubStack();

			cboCreateScheme = UiKit.Dropdown();   // items added in IpkSigningForm.Create.cs
			cboExponent     = UiKit.Dropdown();

			txtCreateRid     = UiKit.Field("Set by scheme",   maxLength: 10);
			txtBin           = UiKit.Field("6 to 8 digits",   maxLength: 8);
			txtCreateExpiry  = UiKit.Field("MMYY",            maxLength: 4);
			txtIpkLength     = UiKit.Field("Bits, e.g. 1408", maxLength: 4);
			txtCreateCaIndex = UiKit.Field("e.g. AA",         maxLength: 2);
			txtTracking      = UiKit.Field("6 digits",        maxLength: 6);
			txtServiceId     = UiKit.Field("8 hex",           maxLength: 8);

			lblCreateScheme  = UiKit.FieldLabel("Scheme");
			lblCreateRid     = UiKit.FieldLabel("RID");
			lblBin           = UiKit.FieldLabel("BIN");
			lblCreateExpiry  = UiKit.FieldLabel("Expiry");
			lblIpkLength     = UiKit.FieldLabel("IPK length");
			lblExponent      = UiKit.FieldLabel("Exponent");
			lblCreateCaIndex = UiKit.FieldLabel("CA index");
			lblTracking      = UiKit.FieldLabel("Tracking no.");
			lblServiceId     = UiKit.FieldLabel("Service ID");

			UiKit.AddRow(s, UiKit.TwoColumns(
				UiKit.FieldBlock(lblCreateScheme, UiKit.ComboShell(cboCreateScheme), null),
				UiKit.FieldBlock(lblCreateRid, UiKit.InputShell(txtCreateRid), null)));
			UiKit.AddRow(s, UiKit.TwoColumns(
				UiKit.FieldBlock(lblBin, UiKit.InputShell(txtBin), null),
				UiKit.FieldBlock(lblCreateExpiry, UiKit.InputShell(txtCreateExpiry), null)));
			UiKit.AddRow(s, UiKit.TwoColumns(
				UiKit.FieldBlock(lblIpkLength, UiKit.InputShell(txtIpkLength), null),
				UiKit.FieldBlock(lblExponent, UiKit.ComboShell(cboExponent), null)));
			// Three short values share the last row so the buttons stay in view.
			// Tracking no. and Service ID apply to Visa, UnionPay and Maal only and
			// are dimmed for every other scheme.
			UiKit.AddRow(s, UiKit.ThreeColumns(
				UiKit.FieldBlock(lblCreateCaIndex, UiKit.InputShell(txtCreateCaIndex), null),
				UiKit.FieldBlock(lblTracking, UiKit.InputShell(txtTracking), null),
				UiKit.FieldBlock(lblServiceId, UiKit.InputShell(txtServiceId), null)));
			pathTips.SetToolTip(txtTracking, "Visa, UnionPay and Maal only.");
			pathTips.SetToolTip(txtServiceId, "Visa, UnionPay and Maal only. Defaults to 10100000.");

			UiKit.AddRow(s, UiKit.Divider());

			btnCreate      = UiKit.PrimaryButton("Create", 128, Glyph.Create, "Create the issuer public key request");
			btnExport      = UiKit.GhostButton("Export…", 120, Glyph.Export, "Export the request");
			btnCreateClear = UiKit.GhostButton("Clear", 96, Glyph.Clear, "Clear the request form", accent: UiKit.Danger);
			UiKit.AddRow(s, UiKit.ButtonGrid((btnCreate, 40f), (btnExport, 35f), (btnCreateClear, 25f)));

			lblCreateSavedPath = UiKit.SavedPathLink();
			UiKit.AddRow(s, lblCreateSavedPath);
			return s;
		}

		// ── SIGN MODE (unchanged behaviour) ─────────────────────────────
		private TableLayoutPanel BuildSignStack()
		{
			var s = UiKit.SubStack();

			// Items populated at runtime from schemes.json (see IpkSigningForm ctor).
			cboScheme = UiKit.Dropdown();

			txtRequestPath = UiKit.PathField("Select request file…", pathTips);
			btnBrowse      = UiKit.BrowseButton();
			txtCaKeyPath   = UiKit.PathField("Select CA key-pair file…", pathTips);
			btnBrowseCaKey = UiKit.BrowseButton();

			txtCaIndex = UiKit.Field("e.g. AA", maxLength: 2);
			txtCaIndex.CharacterCasing = CharacterCasing.Upper;
			txtCaIndex.TextAlign = HorizontalAlignment.Center;
			var caIndexShell = UiKit.InputShell(txtCaIndex);

			lblScheme      = UiKit.FieldLabel("Scheme");
			lblRequestFile = UiKit.FieldLabel("IPK request file");
			lblCaKeyPair   = UiKit.FieldLabel("CA key pair");
			lblCaIndex     = UiKit.FieldLabel("CA index");

			UiKit.AddRow(s, UiKit.TwoColumns(
				UiKit.FieldBlock(lblScheme, UiKit.ComboShell(cboScheme), "Only Visa is supported for now."),
				UiKit.FieldBlock(lblCaIndex, caIndexShell, "Same as the key-pair file."),
				leftPercent: 60f));
			UiKit.AddRow(s, UiKit.FieldBlock(lblRequestFile, UiKit.PickerRow(txtRequestPath, btnBrowse),
				"Issuer request file: .inp, .sip or .bin"));
			UiKit.AddRow(s, UiKit.FieldBlock(lblCaKeyPair, UiKit.PickerRow(txtCaKeyPath, btnBrowseCaKey),
				"The ca_keypair_XX.txt file produced on the CA Creation tab."));

			UiKit.AddRow(s, UiKit.Divider());

			btnSign  = UiKit.PrimaryButton("Sign IPK", 148, Glyph.Certify, "Sign the issuer public key");
			btnClear = UiKit.GhostButton("Clear", 96, Glyph.Clear, "Clear the signing form", accent: UiKit.Danger);
			UiKit.AddRow(s, UiKit.ButtonRow(btnSign, btnClear));

			// Saved-path link (clickable — opens the folder in Explorer)
			lblSavedPath = UiKit.SavedPathLink();
			UiKit.AddRow(s, lblSavedPath);
			return s;
		}
	}
}
