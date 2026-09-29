using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace TLV_Parser
{
	// ── IPK REQUEST CREATION (Create mode of the IPK tab) ────────────────
	// UI glue only: the request formats and crypto live in IpkRequestBuilder.
	public partial class IpkSigningForm
	{
		private const string DefaultServiceId = "10100000";

		// Result of the most recent Create; Export writes it to disk.
		private IpkRequestResult _lastRequest;

		private void InitCreateMode()
		{
			cboCreateScheme.Items.Clear();
			cboCreateScheme.Items.Add(SelectPlaceholder);
			foreach (var s in Schemes) cboCreateScheme.Items.Add(s.Name);
			cboCreateScheme.SelectedIndex = 0;

			cboExponent.Items.Clear();
			cboExponent.Items.Add("03  (3)");
			cboExponent.Items.Add("010001  (65537)");
			cboExponent.SelectedIndex = 0;

			// Changing the scheme starts a fresh request: values typed for one scheme
			// (a Visa BIN, a tracking number) must not carry over to another.
			cboCreateScheme.SelectedIndexChanged += (s, e) =>
			{
				ClearCreateInputs();
				ApplyCreateScheme();
			};
			ApplyCreateScheme();

			btnCreate.Click      += BtnCreate_Click;
			btnExport.Click      += BtnExport_Click;
			btnCreateClear.Click += BtnCreateClear_Click;
			lblCreateSavedPath.LinkClicked += LblSavedPath_Click;

			// Input filters
			txtBin.KeyPress           += (s, e) => FilterDigits(e);
			txtCreateExpiry.KeyPress  += (s, e) => FilterDigits(e);
			txtIpkLength.KeyPress     += (s, e) => FilterDigits(e);
			txtTracking.KeyPress      += (s, e) => FilterDigits(e);
			txtCreateCaIndex.KeyPress += (s, e) => FilterHex(e);
			txtCreateRid.KeyPress     += (s, e) => FilterHex(e);
			txtServiceId.KeyPress     += (s, e) => FilterHex(e);

			txtCreateCaIndex.TextChanged += (s, e) => ForceUpper(txtCreateCaIndex);
			txtCreateRid.TextChanged     += (s, e) => ForceUpper(txtCreateRid);
			txtServiceId.TextChanged     += (s, e) => ForceUpper(txtServiceId);
		}

		// Scheme drives the RID and which scheme-specific fields apply.
		private void ApplyCreateScheme()
		{
			string scheme = cboCreateScheme.SelectedItem?.ToString() ?? "";
			var sel = Schemes.FirstOrDefault(x => x.Name == scheme);
			txtCreateRid.Text = sel?.Rid ?? "";

			// Tracking number and service identifier: Visa, UnionPay and Maal only.
			bool tracking = IpkRequestBuilder.UsesTracking(scheme);
			SetCreateFieldEnabled(txtTracking, lblTracking, tracking);
			SetCreateFieldEnabled(txtServiceId, lblServiceId, tracking);
			if (tracking && txtServiceId.TextLength == 0) txtServiceId.Text = DefaultServiceId;
		}

		private static void SetCreateFieldEnabled(TextBox tb, Label lbl, bool enabled)
		{
			tb.Enabled = enabled;
			lbl.ForeColor = enabled ? UiKit.TextPrimary : UiKit.LabelCaption;
			if (!enabled) tb.Clear();
		}

		private static void FilterDigits(KeyPressEventArgs e)
		{
			if (char.IsControl(e.KeyChar)) return;
			if (!char.IsDigit(e.KeyChar)) e.Handled = true;
		}

		// ── CREATE ───────────────────────────────────────────────────────
		private void BtnCreate_Click(object sender, EventArgs e)
		{
			if (!TryValidateCreate(out var inputs, out string error))
			{
				MessageBox.Show(error, "Validation Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}

			Cursor = Cursors.WaitCursor;
			btnCreate.Enabled = false;
			txtOutput.Clear();
			_lastRequest = null;
			lblCreateSavedPath.Text = "";
			lblCreateSavedPath.Links.Clear();

			try
			{
				_lastRequest = IpkRequestBuilder.Create(inputs);
				txtOutput.Text = FormatCreatedRequest(_lastRequest);
			}
			catch (CryptographicException ex)
			{
				MessageBox.Show($"Unable to generate a {inputs.LengthBits}-bit key.\n\n{ex.Message}",
					"Key Generation Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
			catch (Exception ex)
			{
				MessageBox.Show($"Unexpected error:\n\n{ex.Message}",
					"Creation Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
			finally
			{
				Cursor = Cursors.Default;
				btnCreate.Enabled = true;
			}
		}

		private bool TryValidateCreate(out IpkRequestInputs inputs, out string error)
		{
			string scheme = cboCreateScheme.SelectedItem?.ToString() ?? "";
			inputs = new IpkRequestInputs
			{
				Scheme      = scheme,
				Rid         = (txtCreateRid.Text ?? "").Trim().ToUpperInvariant(),
				CaIndex     = (txtCreateCaIndex.Text ?? "").Trim().ToUpperInvariant(),
				Bin         = (txtBin.Text ?? "").Trim(),
				Expiry      = (txtCreateExpiry.Text ?? "").Trim(),
				ExponentHex = cboExponent.SelectedIndex == 1 ? "010001" : "03",
				Tracking    = (txtTracking.Text ?? "").Trim(),
				ServiceId   = (txtServiceId.Text ?? "").Trim().ToUpperInvariant()
			};

			var errors = new List<string>();

			if (!Schemes.Any(s => s.Name == scheme))
				errors.Add("• Please select a scheme from the dropdown.");

			if (inputs.Bin.Length < 6 || inputs.Bin.Length > 8 || !inputs.Bin.All(char.IsDigit))
				errors.Add("• BIN must be 6 to 8 numeric digits.");
			else if (!IpkRequestBuilder.BinMatchesScheme(scheme, inputs.Bin))
				errors.Add($"• A {scheme} BIN must start with {IpkRequestBuilder.RequiredBinPrefix(scheme)}.");

			if (inputs.Rid.Length != 10 || inputs.Rid[0] != 'A' || !IsHex(inputs.Rid))
				errors.Add("• RID must start with 'A' and be exactly 10 hexadecimal characters.");

			if (inputs.CaIndex.Length != 2 || !IsHex(inputs.CaIndex))
				errors.Add("• CA Index must be exactly 2 hexadecimal characters.");

			if (inputs.Expiry.Length != 4 || !inputs.Expiry.All(char.IsDigit))
				errors.Add("• Expiry must be 4 numeric characters in MMYY format.");
			else
			{
				int mm = int.Parse(inputs.Expiry.Substring(0, 2));
				int yy = int.Parse(inputs.Expiry.Substring(2, 2));
				if (mm < 1 || mm > 12)
					errors.Add("• Expiry month (MM) must be between 01 and 12.");
				else if (new DateTime(2000 + yy, mm, 1) < new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1))
					errors.Add("• Expiry cannot be earlier than the current month.");
			}

			// Both request layouts hold the key length in one byte, and an
			// issuer key can never be longer than the largest CA key (1984).
			string rawLen = (txtIpkLength.Text ?? "").Trim();
			if (rawLen.Length == 0 || !rawLen.All(char.IsDigit))
				errors.Add("• IPK Length must be numeric (bits).");
			else
			{
				inputs.LengthBits = int.Parse(rawLen);
				if (inputs.LengthBits % 8 != 0)
					errors.Add("• IPK Length must be divisible by 8.");
				else if (inputs.LengthBits < 512 || inputs.LengthBits > 1984)
					errors.Add("• IPK Length must be between 512 and 1984 bits.");
			}

			if (IpkRequestBuilder.UsesTracking(scheme)
				&& (inputs.Tracking.Length != 6 || !inputs.Tracking.All(char.IsDigit)))
				errors.Add("• Tracking Number must be exactly 6 numeric digits.");

			if (IpkRequestBuilder.UsesVisaLayout(scheme)
				&& (inputs.ServiceId.Length != 8 || !IsHex(inputs.ServiceId)))
				errors.Add("• Service Identifier must be exactly 8 hexadecimal characters.");


			error = errors.Count > 0
				? "Please correct the following:\n\n" + string.Join("\n", errors)
				: "";
			return errors.Count == 0;
		}

		// ── EXPORT ───────────────────────────────────────────────────────
		private void BtnExport_Click(object sender, EventArgs e)
		{
			if (_lastRequest == null)
			{
				MessageBox.Show("Create an IPK request first, then click Export.",
					"Nothing to Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			var r = _lastRequest;
			string folderName = $"IPK_{r.Scheme}_{r.Bin}_{r.LengthBits}_{r.Expiry}";

			using var dlg = new FolderBrowserDialog
			{
				Description = $"Choose a parent folder. A sub-folder named '{folderName}' will be created.",
				UseDescriptionForTitle = true,
				ShowNewFolderButton = true
			};
			if (dlg.ShowDialog() != DialogResult.OK) return;

			string targetDir = Path.Combine(dlg.SelectedPath, folderName);
			try
			{
				Directory.CreateDirectory(targetDir);

				// Request file: binary .inp (Visa layout), binary .sip + .hip (MasterCard layout)
				// or the raw public modulus as <BIN>.bin (Jaywan).
				File.WriteAllBytes(Path.Combine(targetDir, r.FileName), r.FileBytes);
				if (r.HashFileBytes.Length > 0)   // MasterCard layout: companion hash file
					File.WriteAllBytes(Path.Combine(targetDir, r.HashFileName), r.HashFileBytes);
				File.WriteAllText(Path.Combine(targetDir, r.FileName + ".txt"), FormatCreatedRequest(r));
				File.WriteAllText(Path.Combine(targetDir, KeyPairFileName(r)), BuildIpkKeyPairDump(r));

				lblCreateSavedPath.Text = $"Saved → {targetDir}  (click to open)";
				lblCreateSavedPath.Links.Clear();
				lblCreateSavedPath.Links.Add(new LinkLabel.Link(
					lblCreateSavedPath.Text.IndexOf(targetDir, StringComparison.Ordinal),
					targetDir.Length, targetDir));
			}
			catch (Exception ex)
			{
				MessageBox.Show($"Could not export the IPK request.\n\n{ex.Message}",
					"Export Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		// ── CLEAR ────────────────────────────────────────────────────────
		private void BtnCreateClear_Click(object sender, EventArgs e)
		{
			cboCreateScheme.SelectedIndex = 0;   // clears the inputs via the scheme-changed handler
			cboExponent.SelectedIndex = 0;
			ClearCreateInputs();                 // also covers the case where it was already on "-- Select --"
			ApplyCreateScheme();
			cboCreateScheme.Focus();
		}

		// Empties every text box in Create mode, plus the result they produced.
		// RID and the default Service ID are then re-applied by ApplyCreateScheme.
		private void ClearCreateInputs()
		{
			foreach (var tb in new[] { txtCreateRid, txtBin, txtCreateExpiry, txtIpkLength,
									   txtCreateCaIndex, txtTracking, txtServiceId })
				tb.Clear();

			txtOutput.Clear();
			_lastRequest = null;                 // Export must not write a request made for another scheme
			lblCreateSavedPath.Text = "";
			lblCreateSavedPath.Links.Clear();
		}

		// ── OUTPUT ───────────────────────────────────────────────────────
		private static string FormatCreatedRequest(IpkRequestResult r)
		{
			if (r.Format == "Jaywan") return FormatModulusOnlyRequest(r);

			bool visa = r.Format == "Visa";
			var sb = new StringBuilder();
			sb.AppendLine("════  IPK REQUEST CREATED  ═══════════════════════════");
			sb.AppendLine();
			sb.AppendLine($"  Scheme            : {r.Scheme}");
			sb.AppendLine($"  Request format    : {r.Format} (binary)");
			sb.AppendLine($"  RID               : {r.Rid}");
			sb.AppendLine($"  CA Index          : {r.CaIndex}   (used when the CA signs; not part of the request)");
			sb.AppendLine($"  BIN               : {r.Bin}   (in request: {r.BinField})");
			sb.AppendLine($"  Expiry            : {r.Expiry.Substring(0, 2)}/{r.Expiry.Substring(2, 2)} ({r.Expiry})");
			if (visa)
			{
				sb.AppendLine($"  Service Identifier: {r.ServiceId}");
				sb.AppendLine($"  Tracking Number   : {r.Reference}");
			}
			else
			{
				sb.AppendLine($"  IPK Index         : {r.IpkIndex}   (auto-generated; clear header, .hip and file names)");
				sb.AppendLine($"  Cert Serial No.   : {r.Reference}   (auto-generated; inside the signed block)");
			}
			sb.AppendLine($"  IPK length        : {r.LengthBits} bits ({r.LengthBytes} bytes)");
			sb.AppendLine($"  Exponent          : {r.ExponentHex}");
			sb.AppendLine($"  Request file      : {r.FileName}");
			if (!visa) sb.AppendLine($"  Hash file         : {r.HashFileName}");
			sb.AppendLine();
			sb.AppendLine("──  IPK MODULUS  ─────────────────────────────────────");
			sb.AppendLine(r.ModulusHex);
			sb.AppendLine();
			sb.AppendLine("──  HASH INPUT  ──────────────────────────────────────");
			sb.AppendLine(r.HashInputHex);
			sb.AppendLine();
			sb.AppendLine("──  HASH (SHA-1)  ────────────────────────────────────");
			sb.AppendLine(r.HashHex);
			sb.AppendLine();
			sb.AppendLine("──  PLAIN BLOCK (before self-signing)  ───────────────");
			sb.AppendLine(r.PlainHex);
			sb.AppendLine();
			sb.AppendLine("──  SELF-SIGNED BLOCK  ───────────────────────────────");
			sb.AppendLine(r.SelfSignedHex);
			sb.AppendLine();
			sb.AppendLine("──  REQUEST (hex)  ───────────────────────────────────");
			sb.AppendLine(r.RequestHex);
			if (!visa)
			{
				sb.AppendLine();
				sb.AppendLine("──  HASH FILE .hip: BIN || Index || 01 || SHA-1(BIN || Index || Modulus || Exp)");
				sb.AppendLine(r.HashFileHex);
			}
			return sb.ToString();
		}

		// Jaywan: the request file is the raw public modulus and nothing else.
		private static string FormatModulusOnlyRequest(IpkRequestResult r)
		{
			var sb = new StringBuilder();
			sb.AppendLine("════  IPK REQUEST CREATED  ═══════════════════════════");
			sb.AppendLine();
			sb.AppendLine($"  Scheme            : {r.Scheme}");
			sb.AppendLine($"  Request format    : public modulus only (binary, {r.LengthBytes} bytes)");
			sb.AppendLine($"  Request file      : {r.FileName}");
			sb.AppendLine($"  BIN               : {r.Bin}");
			sb.AppendLine($"  IPK length        : {r.LengthBits} bits ({r.LengthBytes} bytes)");
			sb.AppendLine($"  Exponent          : {r.ExponentHex}   (key pair only; not in the request file)");
			sb.AppendLine();
			sb.AppendLine("  Recorded with the key pair, not in the request file:");
			sb.AppendLine($"  RID               : {r.Rid}");
			sb.AppendLine($"  CA Index          : {r.CaIndex}");
			sb.AppendLine($"  Expiry            : {r.Expiry.Substring(0, 2)}/{r.Expiry.Substring(2, 2)} ({r.Expiry})");
			sb.AppendLine();
			sb.AppendLine("──  PUBLIC MODULUS (file content, hex)  ──────────────");
			sb.AppendLine(r.ModulusHex);
			sb.AppendLine();
			sb.AppendLine("──  PUBLIC MODULUS (Base64, for reference)  ──────────");
			sb.AppendLine(Convert.ToBase64String(r.FileBytes));
			return sb.ToString();
		}

		private static string KeyPairFileName(IpkRequestResult r) =>
			r.Reference.Length > 0 ? $"ipk_keypair_{r.Bin}_{r.Reference}.txt" : $"ipk_keypair_{r.Bin}.txt";

		private static string BuildIpkKeyPairDump(IpkRequestResult r)
		{
			var sb = new StringBuilder();
			sb.AppendLine("# Issuer RSA Key Pair");
			sb.AppendLine($"# Generated : {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
			sb.AppendLine();
			sb.AppendLine($"SCHEME           = {r.Scheme}");
			sb.AppendLine($"RID              = {r.Rid}");
			sb.AppendLine($"CA_INDEX         = {r.CaIndex}");
			sb.AppendLine($"BIN              = {r.Bin}");
			sb.AppendLine($"EXPIRY_MMYY      = {r.Expiry}");
			if (r.Reference.Length > 0)
				sb.AppendLine($"{(r.Format == "Visa" ? "TRACKING_NUMBER " : "CERT_SERIAL_NO  ")} = {r.Reference}");
			if (r.IpkIndex.Length > 0)  sb.AppendLine($"IPK_INDEX        = {r.IpkIndex}");
			sb.AppendLine($"KEY_LENGTH_BITS  = {r.LengthBits}");
			sb.AppendLine($"KEY_LENGTH_BYTES = {r.LengthBytes}");
			sb.AppendLine($"PUBLIC_EXPONENT  = {r.ExponentHex}");
			sb.AppendLine();
			sb.AppendLine("PUBLIC_MODULUS:");
			sb.AppendLine(r.ModulusHex);
			sb.AppendLine();
			sb.AppendLine("PRIVATE_EXPONENT:");
			sb.AppendLine(r.PrivateExponentHex);
			return sb.ToString();
		}
	}
}
