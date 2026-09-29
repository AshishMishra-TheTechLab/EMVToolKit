using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace TLV_Parser
{
	public partial class CaCreatorForm : UserControl
	{
		private sealed class SchemeEntry
		{
			public string Name { get; set; } = "";
			public string Rid  { get; set; } = "";
		}

		// Placeholder item shown at the top of the scheme dropdown.
		// Blocks generation until the user picks a real scheme.
		private const string SelectPlaceholder = "-- Select --";

		// Loaded once at first use from schemes.json next to the exe.
		private static readonly List<SchemeEntry> Schemes = LoadSchemes();

		// Cached result from the most recent successful generation.
		private CaResult _lastCa;

		public CaCreatorForm()
		{
			InitializeComponent();

			// Populate scheme dropdown: placeholder first, then config entries
			cboScheme.Items.Clear();
			cboScheme.Items.Add(SelectPlaceholder);
			foreach (var s in Schemes) cboScheme.Items.Add(s.Name);
			cboScheme.SelectedIndex = 0;

			cboScheme.SelectedIndexChanged += (s, e) =>
			{
				AutoFillRidFromScheme();
				ApplySchemeFieldStates();
			};
			AutoFillRidFromScheme();      // seed RID = "0"
			ApplySchemeFieldStates();     // seed disabled state

			btnGenerate.Click        += BtnGenerate_Click;
			btnSave.Click            += BtnSave_Click;
			btnClear.Click           += BtnClear_Click;
			btnBrowseCa.Click        += BtnBrowseCa_Click;
			lblSavedPath.LinkClicked += LblSavedPath_Click;

			// Input filters
			txtLength.KeyPress    += (s, e) => FilterDigits(e);
			txtExpiry.KeyPress    += (s, e) => FilterDigits(e);
			txtCaIndex.KeyPress   += (s, e) => FilterHex(e);
			txtRid.KeyPress       += (s, e) => FilterHex(e);
			txtServiceId.KeyPress += (s, e) => FilterHex(e);

			// Auto-uppercase hex fields
			txtRid.TextChanged       += (s, e) => ForceUpper(txtRid);
			txtCaIndex.TextChanged   += (s, e) => ForceUpper(txtCaIndex);
			txtServiceId.TextChanged += (s, e) => ForceUpper(txtServiceId);
		}

		private void AutoFillRidFromScheme()
		{
			var sel = Schemes.FirstOrDefault(s => s.Name == cboScheme.SelectedItem?.ToString());
			// When the placeholder (or any non-scheme item) is selected, show "0".
			txtRid.Text = sel?.Rid ?? "0";
		}

		// Enable scheme-specific fields. MasterCard's Cert Serial is auto-generated
		// and not shown in the UI, so only Service ID (Visa) needs toggling.
		private void ApplySchemeFieldStates()
		{
			string scheme = cboScheme.SelectedItem?.ToString() ?? "";
			SetFieldEnabled(txtServiceId, lblServiceId, UsesVisaFormat(scheme));
		}

		private static void SetFieldEnabled(TextBox tb, Label lbl, bool enabled)
		{
			tb.Enabled = enabled;
			lbl.ForeColor = enabled ? TextPrimary : LabelCaption;
			if (!enabled) tb.Clear();
		}

		// ── LOAD SCHEMES FROM CONFIG ─────────────────────────────────────
		private static List<SchemeEntry> LoadSchemes()
		{
			try
			{
				string path = Path.Combine(AppContext.BaseDirectory, "schemes.json");
				if (File.Exists(path))
				{
					using var doc = JsonDocument.Parse(File.ReadAllText(path));
					var list = new List<SchemeEntry>();
					foreach (var el in doc.RootElement.GetProperty("schemes").EnumerateArray())
					{
						list.Add(new SchemeEntry
						{
							Name = el.GetProperty("name").GetString() ?? "",
							Rid  = (el.GetProperty("rid").GetString() ?? "").Trim().ToUpperInvariant()
						});
					}
					if (list.Count > 0) return list;
				}
			}
			catch { /* fall through to defaults */ }

			return new List<SchemeEntry>
			{
				new() { Name = "Visa",       Rid = "A000000003" },
				new() { Name = "MasterCard", Rid = "A000000004" },
				new() { Name = "Maal",       Rid = "A000000941" },
				new() { Name = "Jaywan",     Rid = "A000000912" },
				new() { Name = "Himyan",     Rid = "A000000884" },
				new() { Name = "UnionPay",   Rid = "A000000333" }
			};
		}

		// ── GENERATE ─────────────────────────────────────────────────────
		private void BtnGenerate_Click(object sender, EventArgs e)
		{
			if (!TryValidate(out var inputs, out string error))
			{
				MessageBox.Show(error, "Validation Failed",
					MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}

			Cursor = Cursors.WaitCursor;
			btnGenerate.Enabled = false;
			txtOutput.Clear();
			_lastCa = null;

			try
			{
				CaResult result = inputs.Scheme switch
				{
					"Visa"       => GenerateVisaCa(inputs),
					"UnionPay"   => GenerateVisaCa(inputs),         // identical format to Visa; only the file name differs
					"Maal"       => GenerateVisaCa(inputs),         // Visa CA generation logic
					"Jaywan"     => GenerateVisaCa(inputs),         // Visa CA generation logic
					"MasterCard" => GenerateMasterCardCa(inputs),
					"Himyan"     => GenerateMasterCardCa(inputs),   // identical format to MasterCard
					_            => null
				};

				if (result != null)
				{
					_lastCa = result;
					txtOutput.Text = FormatOutput(result);
				}
				else
				{
					txtOutput.Text =
						$"Full CA generation for \"{inputs.Scheme}\" is not implemented yet.\n" +
						"Supported end-to-end: Visa, UnionPay, Maal, Jaywan, MasterCard and Himyan.\n\n" +
						$"Validated inputs:\n" +
						$"  Scheme      : {inputs.Scheme}\n" +
						$"  Length      : {inputs.LengthBits} bits\n" +
						$"  CA Index    : {inputs.CaIndex}\n" +
						$"  RID         : {inputs.Rid}\n" +
						$"  Expiry      : {FormatExpiry(inputs.Expiry)} ({inputs.Expiry})\n";
				}
			}
			catch (CryptographicException ex)
			{
				MessageBox.Show(
					$"Unable to generate a {inputs.LengthBits}-bit key on this machine.\n\n{ex.Message}",
					"Key Generation Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
			catch (Exception ex)
			{
				MessageBox.Show($"Unexpected error:\n\n{ex.Message}",
					"Generation Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
			finally
			{
				Cursor = Cursors.Default;
				btnGenerate.Enabled = true;
			}
		}

		// ── SAVE RECORD TO FILE ──────────────────────────────────────────
		private void BtnSave_Click(object sender, EventArgs e)
		{
			if (_lastCa == null)
			{
				MessageBox.Show(
					"Generate a CA record first, then click Save.",
					"Nothing to Save", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			using var dlg = new FolderBrowserDialog
			{
				Description = "Choose a parent folder. A sub-folder named " +
							   $"'{BuildFolderName(_lastCa)}' will be created.",
				UseDescriptionForTitle = true,
				ShowNewFolderButton = true
			};
			if (dlg.ShowDialog() != DialogResult.OK) return;

			string targetDir   = Path.Combine(dlg.SelectedPath, BuildFolderName(_lastCa));
			string recordPath  = Path.Combine(targetDir, _lastCa.FileName);
			string txtPath     = Path.Combine(targetDir, _lastCa.FileName + ".txt");
			string keyPath     = Path.Combine(targetDir, $"ca_keypair_{_lastCa.CaIndex}.txt");

			try
			{
				Directory.CreateDirectory(targetDir);

				// Main record file — raw binary of the final CA record.
				//   Visa       → {ServiceID}.V{CAIndex}
				//   UnionPay   → {ServiceID}.C{CAIndex}
				//   MasterCard → MCI{CAIndex}.sep
				byte[] recordBytes = HexToBytes(_lastCa.FinalHex);
				using (var fs = new FileStream(recordPath, FileMode.Create, FileAccess.ReadWrite))
				{
					fs.Write(recordBytes, 0, recordBytes.Length);
				}

				// .hep companion file — only emitted for MasterCard-format schemes.
				// Format: RID(5) || CAIdx(1) || 01 || HepHash(20) = 27 B.
				if (UsesMasterCardFormat(_lastCa.Scheme))
				{
					string baseName     = Path.GetFileNameWithoutExtension(_lastCa.FileName);
					string hepPath      = Path.Combine(targetDir, baseName + ".hep");
					byte[] ridBytes     = HexToBytes(_lastCa.Rid);
					byte   caIdxByte    = (byte)Convert.ToInt32(_lastCa.CaIndex, 16);
					byte[] hepHashBytes = HexToBytes(_lastCa.HepHashHex);
					byte[] hepBytes     = new byte[5 + 1 + 1 + 20];
					Buffer.BlockCopy(ridBytes, 0, hepBytes, 0, 5);
					hepBytes[5] = caIdxByte;
					hepBytes[6] = 0x01;
					Buffer.BlockCopy(hepHashBytes, 0, hepBytes, 7, 20);
					using var fs = new FileStream(hepPath, FileMode.Create, FileAccess.ReadWrite);
					fs.Write(hepBytes, 0, hepBytes.Length);
				}

				File.WriteAllText(txtPath, BuildClearDataDump(_lastCa));
				File.WriteAllText(keyPath, BuildKeyPairDump(_lastCa));

				// Register the new CA in the dictionary so the Certification tab
				// finds it by RID and index without any typing.
				try
				{
					CaKeyStore.Current.Add(_lastCa.Scheme, _lastCa.Rid, _lastCa.CaIndex, _lastCa.ModulusHex, _lastCa.ExponentHex,
						$"Generated on the CA tab: {_lastCa.FileName}");
				}
				catch (Exception ex)
				{
					MessageBox.Show($"The CA record was saved but could not be added to the CA dictionary.\n\n{ex.Message}",
						"CA Dictionary", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				}

				lblSavedPath.Text = $"Saved → {targetDir}  (click to open)";
				lblSavedPath.Links.Clear();
				lblSavedPath.Links.Add(new LinkLabel.Link(
					lblSavedPath.Text.IndexOf(targetDir, StringComparison.Ordinal),
					targetDir.Length,
					targetDir));

				ResetFormFields();
			}
			catch (Exception ex)
			{
				MessageBox.Show($"Could not save files:\n\n{ex.Message}",
					"Save Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		private void LblSavedPath_Click(object sender, LinkLabelLinkClickedEventArgs e)
		{
			if (e.Link?.LinkData is not string path || string.IsNullOrEmpty(path)) return;
			if (!Directory.Exists(path)) return;
			try
			{
				System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
				{
					FileName = path,
					UseShellExecute = true
				});
			}
			catch { /* non-fatal */ }
		}

		private void ResetFormFields()
		{
			cboScheme.SelectedIndex = 0;   // "-- Select --"
			AutoFillRidFromScheme();       // RID → "0"
			ApplySchemeFieldStates();
			txtLength.Clear();
			txtCaIndex.Clear();
			txtExpiry.Clear();
			txtServiceId.Clear();
			txtOutput.Clear();
			_lastCa = null;
			cboScheme.Focus();
		}

		private void BtnClear_Click(object sender, EventArgs e)
		{
			ResetFormFields();
			txtCaFilePath.Clear();
			lblSavedPath.Text = "";
			lblSavedPath.Links.Clear();
		}

		// ── BROWSE + PARSE AN EXISTING CA RECORD ─────────────────────────
		// Fills the form from the file and prints the breakdown, including
		// the self-signature check, in the output pane.
		private void BtnBrowseCa_Click(object sender, EventArgs e)
		{
			using var dlg = new OpenFileDialog
			{
				Title = "Select a CA public key record",
				Filter = "CA record files (*.V*;*.C*;*.sep)|*.V*;*.C*;*.sep|All files (*.*)|*.*"
			};
			if (dlg.ShowDialog() != DialogResult.OK) return;

			try
			{
				var parsed = CaRecordParser.Parse(File.ReadAllBytes(dlg.FileName));

				txtCaFilePath.Text = dlg.FileName;
				_lastCa = null;                 // nothing generated: Save Record stays inactive
				lblSavedPath.Text = "";
				lblSavedPath.Links.Clear();

				FillFormFrom(parsed);
				txtOutput.Text = FormatParsedCa(parsed, Path.GetFileName(dlg.FileName), SchemeNameForRid(parsed.Rid));
			}
			catch (Exception ex)
			{
				MessageBox.Show(
					$"Could not parse the selected file as a CA record.\n\n{ex.Message}",
					"CA Parse Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		private static string SchemeNameForRid(string rid) =>
			Schemes.FirstOrDefault(s => string.Equals(s.Rid, rid, StringComparison.OrdinalIgnoreCase))?.Name;

		private void FillFormFrom(ParsedCaRecord p)
		{
			// Selecting the scheme also sets the RID and enables Service ID
			// where it applies; unknown RIDs leave the dropdown on "-- Select --".
			string scheme = SchemeNameForRid(p.Rid);
			int idx = scheme == null ? 0 : cboScheme.Items.IndexOf(scheme);
			cboScheme.SelectedIndex = Math.Max(0, idx);

			txtRid.Text     = p.Rid;
			txtLength.Text  = p.KeyLengthBits.ToString("D4");
			txtCaIndex.Text = p.CaIndex;
			txtExpiry.Text  = p.Expiry;
			if (txtServiceId.Enabled) txtServiceId.Text = p.ServiceId;
		}

		private static string FormatParsedCa(ParsedCaRecord p, string fileName, string scheme)
		{
			var sb = new StringBuilder();
			sb.AppendLine("════  PARSED CA RECORD  ══════════════════════════════");
			sb.AppendLine();
			sb.AppendLine($"  File              : {fileName}");
			sb.AppendLine($"  Record format     : {p.Format}");
			sb.AppendLine($"  Scheme (by RID)   : {scheme ?? "Unknown RID (not in schemes.json)"}");
			sb.AppendLine($"  RID               : {p.Rid}");
			sb.AppendLine($"  CA Index          : {p.CaIndex}");
			if (p.Format == "Visa")
				sb.AppendLine($"  Service Identifier: {p.ServiceId}");
			else
				sb.AppendLine($"  Cert Serial No.   : {(p.CertSerial.Length > 0 ? p.CertSerial : "(not recovered)")}");
			sb.AppendLine($"  Expiry            : {(p.Expiry.Length == 4 ? $"{FormatExpiry(p.Expiry)} ({p.Expiry})" : "(not recovered)")}");
			sb.AppendLine($"  Key length        : {p.KeyLengthBits} bits ({p.KeyLengthBytes} bytes)");
			sb.AppendLine($"  Exponent          : {p.ExponentHex}");
			sb.AppendLine();

			sb.AppendLine("──  VERIFICATION  ────────────────────────────────────");
			sb.AppendLine($"  Self-signature    : {(p.StructureValid ? "OK" : "FAILED")}");
			sb.AppendLine($"  Embedded hash     : {(p.HashValid ? "OK" : "FAILED")}");
			if (p.Format == "Visa")
				sb.AppendLine($"  File hash         : {(p.FileHashValid ? "OK" : "FAILED")}");
			sb.AppendLine($"  Result            : {(p.Verified ? "VALID CA RECORD" : "NOT VERIFIED")}");
			foreach (var problem in p.Problems)
				sb.AppendLine($"    ! {problem}");
			sb.AppendLine();

			sb.AppendLine("──  MODULUS  ─────────────────────────────────────────");
			sb.AppendLine(p.ModulusHex);
			sb.AppendLine();
			if (p.Format == "Visa")
			{
				sb.AppendLine("──  HASH (in file)  ──────────────────────────────────");
				sb.AppendLine(p.FileHashHex);
				sb.AppendLine();
			}
			sb.AppendLine("──  HASH (recomputed)  ───────────────────────────────");
			sb.AppendLine(p.ComputedHashHex);
			sb.AppendLine();
			sb.AppendLine("──  SIGNATURE  ───────────────────────────────────────");
			sb.AppendLine(p.SignatureHex);
			sb.AppendLine();
			sb.AppendLine("──  RECOVERED (signature ^ e mod n)  ─────────────────");
			sb.AppendLine(p.RecoveredHex.Length > 0 ? p.RecoveredHex : "(could not be recovered)");
			return sb.ToString();
		}

		// Generates a CA record and returns the binary that Save Record would
		// write. Lets tests round-trip generation through CaRecordParser.
		public static byte[] GenerateRecord(string scheme, string rid, string caIndex,
											string expiryMmYy, int lengthBits, string serviceId)
		{
			var i = new Inputs
			{
				Scheme = scheme, Rid = rid, CaIndex = caIndex, Expiry = expiryMmYy,
				LengthBits = lengthBits,
				ServiceId = (serviceId ?? "").PadRight(8, '0'),
				CertSerial = GenerateCertSerial()
			};
			var result = UsesVisaFormat(scheme) ? GenerateVisaCa(i) : GenerateMasterCardCa(i);
			return HexToBytes(result.FinalHex);
		}

		private static string BuildFolderName(CaResult r) =>
			$"{r.Scheme}_{r.LengthBits}_{r.CaIndex}_{r.Expiry}";

		// ── VALIDATION ───────────────────────────────────────────────────
		private sealed class Inputs
		{
			public string Scheme;
			public int    LengthBits;
			public string CaIndex;
			public string Rid;
			public string Expiry;
			public string ServiceId;    // Visa
			public string CertSerial;   // MasterCard
		}

		private bool TryValidate(out Inputs inputs, out string error)
		{
			inputs = new Inputs
			{
				Scheme    = cboScheme.SelectedItem?.ToString() ?? "",
				CaIndex   = (txtCaIndex.Text   ?? "").Trim().ToUpperInvariant(),
				Rid       = (txtRid.Text       ?? "").Trim().ToUpperInvariant(),
				Expiry    = (txtExpiry.Text    ?? "").Trim(),
				ServiceId = (txtServiceId.Text ?? "").Trim().ToUpperInvariant(),
				CertSerial = ""                 // auto-generated below when needed
			};
			error = "";
			var errors = new List<string>();

			string schemeName = inputs.Scheme;
			if (!Schemes.Any(s => s.Name == schemeName))
				errors.Add("• Please select a scheme from the dropdown.");

			string rawLen = (txtLength.Text ?? "").Trim();
			if (rawLen.Length != 4 || !IsAllDigits(rawLen))
				errors.Add("• Length must be exactly 4 numeric characters.");
			else
			{
				inputs.LengthBits = int.Parse(rawLen);
				if (inputs.LengthBits % 16 != 0)
					errors.Add("• Length must be divisible by 16.");
			}

			if (inputs.CaIndex.Length != 2 || !IsHex(inputs.CaIndex))
				errors.Add("• CA Index must be exactly 2 hexadecimal characters.");

			if (inputs.Rid.Length != 10 || inputs.Rid[0] != 'A' || !IsHex(inputs.Rid))
				errors.Add("• RID must start with 'A' and be exactly 10 hexadecimal characters.");

			if (inputs.Expiry.Length != 4 || !IsAllDigits(inputs.Expiry))
				errors.Add("• Expiry must be 4 numeric characters in MMYY format.");
			else
			{
				int mm = int.Parse(inputs.Expiry.Substring(0, 2));
				int yy = int.Parse(inputs.Expiry.Substring(2, 2));
				if (mm < 1 || mm > 12)
					errors.Add("• Expiry month (MM) must be between 01 and 12.");
				else
				{
					var now = DateTime.Today;
					var exp = new DateTime(2000 + yy, mm, 1);
					var currentMonth = new DateTime(now.Year, now.Month, 1);
					if (exp < currentMonth)
						errors.Add("• Expiry cannot be earlier than the current month.");
				}
			}

			// Scheme-specific extra field
			if (UsesVisaFormat(schemeName))
			{
				if (inputs.ServiceId.Length < 4 || inputs.ServiceId.Length > 8 || !IsHex(inputs.ServiceId))
					errors.Add("• Service Identifier must be 4–8 hexadecimal characters.");
				else
					inputs.ServiceId = inputs.ServiceId.PadRight(8, '0');   // right-pad to 8
			}
			else if (UsesMasterCardFormat(schemeName))
			{
				// Auto-generate a unique 6-digit CA Certificate Serial No.
				inputs.CertSerial = GenerateCertSerial();
			}

			if (errors.Count > 0)
			{
				error = "Please fix the following:\n\n" + string.Join("\n", errors);
				return false;
			}
			return true;
		}

		// ── COMMON RESULT TYPE ───────────────────────────────────────────
		private sealed class CaResult
		{
			public string Scheme, Rid, CaIndex, Expiry;
			public string ServiceId  = "";   // Visa
			public string CertSerial = "";   // MasterCard
			public int    LengthBits, LengthBytes;
			public string ModulusHex, PrivateDHex, ExponentHex;
			// HashHex     = the hash embedded inside the signed plain
			// HepHashHex  = the hash written to the .hep file (always
			//               SHA-1(RID || CAIdx || Mod || Exp))
			public string HashInputHex, HashHex, HepHashHex;
			public string PlainHex, EncryptedHex, FinalHex, Base64, FileName;
		}

		// ── VISA CA GENERATION ───────────────────────────────────────────
		private static CaResult GenerateVisaCa(Inputs i)
		{
			const int publicExponent = 3;
			int keyBytes = i.LengthBits / 8;

			var (n, d) = GenerateRsaKeyWithExponent3(i.LengthBits);

			string modulusHex  = BigIntToFixedHex(n, keyBytes);
			string privateDHex = BigIntToFixedHex(d, keyBytes);
			string exponentHex = publicExponent.ToString("X2"); // "03"

			// Hash = SHA-1( RID || CAIdx || Modulus || Exponent )
			string hashInputHex = i.Rid + i.CaIndex + modulusHex + exponentHex;
			string hashHex = BytesToHex(SHA1.HashData(HexToBytes(hashInputHex)));
			// For Visa the .hep hash is the same as the embedded plain hash.
			string hepHashHex = hashHex;

			// Plain: 21 || SvcID || RID || CAIdx || Expiry || 01 || ModLeft || 01 || 01 || Exp || Hash
			const string header = "21", expoLen = "01", hashAlgo = "01", pkAlgoId = "01";
			int leftmostHexChars = modulusHex.Length - 74;
			string leftmostHex = modulusHex.Substring(0, leftmostHexChars);

			string plainHex =
				header + i.ServiceId + i.Rid + i.CaIndex + i.Expiry +
				expoLen + leftmostHex +
				hashAlgo + pkAlgoId + exponentHex + hashHex;

			// Sign
			BigInteger plainInt = new BigInteger(HexToBytes(plainHex), isUnsigned: true, isBigEndian: true);
			BigInteger sigInt   = BigInteger.ModPow(plainInt, d, n);
			string encryptedHex = BigIntToFixedHex(sigInt, keyBytes);

			// Final: 20 || SvcID || KeyLenBE(2) || 01 || 01 || RID || CAIdx || Mod || Exp || Hash || Sig
			string keyLenBE = keyBytes.ToString("X4");
			const string keyLenIndicator = "01";

			string finalHex =
				"20" + i.ServiceId + keyLenBE + keyLenIndicator + expoLen +
				i.Rid + i.CaIndex + modulusHex + exponentHex + hashHex + encryptedHex;

			return new CaResult
			{
				Scheme       = i.Scheme,
				Rid          = i.Rid,
				CaIndex      = i.CaIndex,
				Expiry       = i.Expiry,
				ServiceId    = i.ServiceId,
				LengthBits   = i.LengthBits,
				LengthBytes  = keyBytes,
				ModulusHex   = modulusHex,
				PrivateDHex  = privateDHex,
				ExponentHex  = exponentHex,
				HashInputHex = hashInputHex,
				HashHex      = hashHex,
				HepHashHex   = hepHashHex,
				PlainHex     = plainHex,
				EncryptedHex = encryptedHex,
				FinalHex     = finalHex,
				Base64       = Convert.ToBase64String(HexToBytes(finalHex)),
				// "Service Identifier" + scheme suffix + "CA Index"
				//   Visa     → 01010000.V04
				//   UnionPay → 01010000.C04
				FileName     = VisaStyleFileName(i.Scheme, i.ServiceId, i.CaIndex)
			};
		}

		// ── MASTERCARD CA GENERATION ─────────────────────────────────────
		// Per spec (D:\MasterCard CA Generation Logic.txt):
		//   Hash input = 10 || RID || Expiry || CertSerial || 01 || 01 || KeyLen(1B)
		//                || 01 || Modulus || Exp
		//   Plain     = 6A || 10 || RID || Expiry || CertSerial || 01 || 01 || KeyLen(1B)
		//                || 01 || ModLeftmost(mod_hex_len-74) || Hash || BC
		//   Signature = plain^d mod n   (raw RSA)
		//   Final     = RID || CAIdx || 01 || KeyLen(1B) || 01 || Modulus || Exp || Sig
		private static CaResult GenerateMasterCardCa(Inputs i)
		{
			const int publicExponent = 3;
			int keyBytes = i.LengthBits / 8;

			var (n, d) = GenerateRsaKeyWithExponent3(i.LengthBits);

			string modulusHex  = BigIntToFixedHex(n, keyBytes);
			string privateDHex = BigIntToFixedHex(d, keyBytes);
			string exponentHex = publicExponent.ToString("X2"); // "03"

			const string fixCertFormat = "10";
			const string hashAlgo      = "01";
			const string pkAlgoId      = "01";
			const string expoLen       = "01";
			const string header        = "6A";
			const string trailer       = "BC";

			// MasterCard CA public-key length is a single byte (e.g. F8 = 248).
			string caKeyLen1B = keyBytes.ToString("X2");

			// (1) Embedded plain hash:
			//     SHA-1( CertFmt || RID || Expiry || CertSerial || 01 || 01 ||
			//            KeyLen(1B) || 01 || Modulus || Exp )
			string hashInputHex =
				fixCertFormat + i.Rid + i.Expiry + i.CertSerial +
				hashAlgo + pkAlgoId + caKeyLen1B + expoLen +
				modulusHex + exponentHex;
			string hashHex = BytesToHex(SHA1.HashData(HexToBytes(hashInputHex)));

			// (2) Separate hash that goes into the .hep file:
			//     SHA-1( RID || CAIdx || Modulus || Exp )  (same as Visa)
			string hepHashHex = BytesToHex(SHA1.HashData(
				HexToBytes(i.Rid + i.CaIndex + modulusHex + exponentHex)));

			// Plain (37 B overhead + leftmost = modulus width).
			// Field order matches the spec doc's text description AND the
			// recovered-plain layout of the reference .sep file:
			//   Header || CertFmt || RID || Expiry || CertSerial || 01 || 01 ||
			//   KeyLen(1B) || 01 || ModulusLeftmost || EmbeddedHash || BC
			int leftmostHexChars = modulusHex.Length - 74;
			string leftmostHex = modulusHex.Substring(0, leftmostHexChars);

			string plainHex =
				header + fixCertFormat + i.Rid + i.Expiry + i.CertSerial +
				hashAlgo + pkAlgoId + caKeyLen1B + expoLen +
				leftmostHex + hashHex + trailer;

			// Sign
			BigInteger plainInt = new BigInteger(HexToBytes(plainHex), isUnsigned: true, isBigEndian: true);
			BigInteger sigInt   = BigInteger.ModPow(plainInt, d, n);
			string encryptedHex = BigIntToFixedHex(sigInt, keyBytes);

			// Final
			string finalHex =
				i.Rid + i.CaIndex + pkAlgoId + caKeyLen1B + expoLen +
				modulusHex + exponentHex + encryptedHex;

			return new CaResult
			{
				Scheme       = i.Scheme,
				Rid          = i.Rid,
				CaIndex      = i.CaIndex,
				Expiry       = i.Expiry,
				CertSerial   = i.CertSerial,
				LengthBits   = i.LengthBits,
				LengthBytes  = keyBytes,
				ModulusHex   = modulusHex,
				PrivateDHex  = privateDHex,
				ExponentHex  = exponentHex,
				HashInputHex = hashInputHex,
				HashHex      = hashHex,
				HepHashHex   = hepHashHex,
				PlainHex     = plainHex,
				EncryptedHex = encryptedHex,
				FinalHex     = finalHex,
				Base64       = Convert.ToBase64String(HexToBytes(finalHex)),
				FileName     = $"{FilePrefixFor(i.Scheme)}{i.CaIndex}.sep"
			};
		}

		// Auto-generated CA Certificate Serial No. — 6 decimal digits
		// (000000 – 999999, fits in the EMV 3-byte field, also valid hex).
		private static string GenerateCertSerial() =>
			RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

		// ── RSA KEY GEN WITH e = 3 ───────────────────────────────────────
		private static (BigInteger N, BigInteger D) GenerateRsaKeyWithExponent3(int keyBits)
		{
			BigInteger e = 3;
			for (int attempt = 0; attempt < 32; attempt++)
			{
				using var rsa = RSA.Create(keyBits);
				var p = rsa.ExportParameters(includePrivateParameters: true);

				BigInteger P = ToBigIntBE(p.P);
				BigInteger Q = ToBigIntBE(p.Q);
				BigInteger phi = (P - BigInteger.One) * (Q - BigInteger.One);

				if (BigInteger.GreatestCommonDivisor(e, phi) != BigInteger.One)
					continue;

				BigInteger n = ToBigIntBE(p.Modulus);
				BigInteger d = ModInverse(e, phi);
				return (n, d);
			}
			throw new CryptographicException(
				"Could not produce a key compatible with public exponent 3 after 32 attempts.");
		}

		// ── KEY-PAIR EXPORT FOR IPK SIGNING ──────────────────────────────
		private static string BuildKeyPairDump(CaResult r)
		{
			var sb = new StringBuilder();
			sb.AppendLine("# CA RSA Key Pair — for IPK signing");
			sb.AppendLine($"# Generated : {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
			sb.AppendLine();
			sb.AppendLine($"SCHEME           = {r.Scheme}");
			sb.AppendLine($"RID              = {r.Rid}");
			sb.AppendLine($"CA_INDEX         = {r.CaIndex}");
			sb.AppendLine($"EXPIRY_MMYY      = {r.Expiry}");
			sb.AppendLine($"KEY_LENGTH_BITS  = {r.LengthBits}");
			sb.AppendLine($"KEY_LENGTH_BYTES = {r.LengthBytes}");
			sb.AppendLine($"PUBLIC_EXPONENT  = {r.ExponentHex}");
			sb.AppendLine();
			sb.AppendLine("PUBLIC_MODULUS:");
			sb.AppendLine(r.ModulusHex);
			sb.AppendLine();
			sb.AppendLine("PRIVATE_EXPONENT:");
			sb.AppendLine(r.PrivateDHex);
			return sb.ToString();
		}

		// ── OUTPUT PANE + CLEAR-DATA DUMP (scheme-aware) ─────────────────
		private static string FormatOutput(CaResult r) =>
			UsesMasterCardFormat(r.Scheme) ? FormatMasterCardOutput(r) : FormatVisaOutput(r);

		private static string BuildClearDataDump(CaResult r) =>
			UsesMasterCardFormat(r.Scheme) ? BuildMasterCardDump(r) : BuildVisaDump(r);

		// Schemes that share the MasterCard CA record / signing layout.
		private static bool UsesMasterCardFormat(string scheme) =>
			scheme == "MasterCard" || scheme == "Himyan";

		// Schemes that share the Visa CA record / signing layout
		// (Service Identifier field, "20"/"21" record headers).
		public static bool UsesVisaFormat(string scheme) =>
			scheme == "Visa" || scheme == "UnionPay" || scheme == "Maal" || scheme == "Jaywan";

		// Binary record file name for Visa-format schemes:
		//   {ServiceID}.{SchemeLetter}{CAIndex}
		//   Visa     → 01010000.V04
		//   UnionPay → 01010000.C04
		//   Maal, Jaywan → 01010000.V04   (same convention as Visa)
		public static string VisaStyleFileName(string scheme, string serviceId, string caIndex)
		{
			string letter = scheme switch
			{
				"UnionPay" => "C",
				_          => "V"
			};
			return $"{serviceId}.{letter}{caIndex}";
		}

		// Three-letter prefix used for the binary record file name.
		private static string FilePrefixFor(string scheme) => scheme switch
		{
			"MasterCard" => "MCI",
			"Himyan"     => "MCI",
			_            => "CA"
		};

		private static string FormatVisaOutput(CaResult r)
		{
			var sb = new StringBuilder();
			sb.AppendLine("════  VISA CA GENERATION  ════════════════════════════");
			sb.AppendLine();
			sb.AppendLine($"  Scheme            : {r.Scheme}");
			sb.AppendLine($"  RID               : {r.Rid}");
			sb.AppendLine($"  CA Index          : {r.CaIndex}");
			sb.AppendLine($"  Expiry            : {FormatExpiry(r.Expiry)}   ({r.Expiry})");
			sb.AppendLine($"  Service Identifier: {r.ServiceId}");
			sb.AppendLine($"  Key Length        : {r.LengthBits} bits   ({r.LengthBytes} bytes)");
			sb.AppendLine($"  Public Exponent   : 0x{r.ExponentHex}");
			sb.AppendLine();
			AppendKeyPairSection(sb, r);
			sb.AppendLine("── HASH (SHA-1 over RID || CAIndex || Modulus || Exponent) ──");
			sb.AppendLine("  Input:");
			sb.AppendLine(Indent(WrapHex(r.HashInputHex, 64), "    "));
			sb.AppendLine($"  Hash  : {r.HashHex}");
			sb.AppendLine();
			AppendPlainSigFinalSections(sb, r);
			return sb.ToString();
		}

		private static string FormatMasterCardOutput(CaResult r)
		{
			var sb = new StringBuilder();
			sb.AppendLine($"════  {r.Scheme.ToUpperInvariant()} CA GENERATION  ══════════════════════");
			sb.AppendLine();
			sb.AppendLine($"  Scheme           : {r.Scheme}");
			sb.AppendLine($"  RID              : {r.Rid}");
			sb.AppendLine($"  CA Index         : {r.CaIndex}");
			sb.AppendLine($"  Expiry           : {FormatExpiry(r.Expiry)}   ({r.Expiry})");
			sb.AppendLine($"  CA Cert Serial   : {r.CertSerial}");
			sb.AppendLine($"  Key Length       : {r.LengthBits} bits   ({r.LengthBytes} bytes)");
			sb.AppendLine($"  Public Exponent  : 0x{r.ExponentHex}");
			sb.AppendLine();
			AppendKeyPairSection(sb, r);
			sb.AppendLine("── HASH (SHA-1 over CertFmt || RID || Expiry || CertSerial || 01 || 01 || KeyLen || 01 || Modulus || Exp) ──");
			sb.AppendLine("  Input:");
			sb.AppendLine(Indent(WrapHex(r.HashInputHex, 64), "    "));
			sb.AppendLine($"  Hash  : {r.HashHex}");
			sb.AppendLine();
			AppendPlainSigFinalSections(sb, r);
			return sb.ToString();
		}

		private static void AppendKeyPairSection(StringBuilder sb, CaResult r)
		{
			sb.AppendLine("── RSA KEY PAIR ──");
			sb.AppendLine("  Public Modulus:");
			sb.AppendLine(Indent(WrapHex(r.ModulusHex, 64), "    "));
			sb.AppendLine("  Private Exponent (D):");
			sb.AppendLine(Indent(WrapHex(r.PrivateDHex, 64), "    "));
			sb.AppendLine();
		}

		private static void AppendPlainSigFinalSections(StringBuilder sb, CaResult r)
		{
			sb.AppendLine("── PLAIN RECORD (before signing) ──");
			sb.AppendLine(Indent(WrapHex(r.PlainHex, 64), "    "));
			sb.AppendLine();
			sb.AppendLine("── SIGNATURE (raw RSA with CA private key) ──");
			sb.AppendLine(Indent(WrapHex(r.EncryptedHex, 64), "    "));
			sb.AppendLine();
			sb.AppendLine("── FINAL CA RECORD (hex) ──");
			sb.AppendLine(Indent(WrapHex(r.FinalHex, 64), "    "));
			sb.AppendLine();
			sb.AppendLine("── BASE64 (for reference) ──");
			sb.AppendLine(Indent(WrapHex(r.Base64, 64), "    "));
			sb.AppendLine();
			sb.AppendLine($"Suggested file name: {r.FileName}");
			sb.AppendLine("Click \"Save Record…\" to write the binary record to disk.");
		}

		// ── CLEAR-DATA DUMPS  ────────────────────────────────────────────
		private static string BuildVisaDump(CaResult r)
		{
			var sb = new StringBuilder();
			DumpHeader(sb, "VISA");

			sb.AppendLine("[1] INPUTS");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine($"  Scheme             : {r.Scheme}");
			sb.AppendLine($"  RID                : {r.Rid}");
			sb.AppendLine($"  CA Index           : {r.CaIndex}");
			sb.AppendLine($"  Expiry (MMYY)      : {r.Expiry}   (= {FormatExpiry(r.Expiry)})");
			sb.AppendLine($"  Service Identifier : {r.ServiceId}");
			sb.AppendLine($"  Key Length         : {r.LengthBits} bits ({r.LengthBytes} bytes)");
			sb.AppendLine($"  Public Exponent    : {r.ExponentHex}");
			sb.AppendLine();

			DumpKeyPair(sb, r);
			DumpHash(sb, r, "SHA-1( RID || CA-Index || Modulus || Exponent )");

			sb.AppendLine("[4] PLAIN RECORD (pre-signing)");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine("  Field layout:");
			sb.AppendLine("    Header (fixed)        : 21                      (1 B)");
			sb.AppendLine($"    Service Identifier    : {r.ServiceId}                (4 B)");
			sb.AppendLine($"    RID                   : {r.Rid}          (5 B)");
			sb.AppendLine($"    CA Index              : {r.CaIndex}                      (1 B)");
			sb.AppendLine($"    CA Expiry (MMYY)      : {r.Expiry}                    (2 B)");
			sb.AppendLine($"    CA Expo Length        : 01                      (1 B)");
			int leftBytes = (r.LengthBytes * 2 - 74) / 2;
			sb.AppendLine($"    PK Leftmost Portion   : {leftBytes} bytes  (mod_hex_len − 74)");
			sb.AppendLine($"    Hash Algo             : 01                      (1 B)");
			sb.AppendLine($"    PK Algorithm Id       : 01                      (1 B)");
			sb.AppendLine($"    CA Pub Key Exponent   : {r.ExponentHex}                      (1 B)");
			sb.AppendLine($"    HASH                  : {r.HashHex}  (20 B)");
			sb.AppendLine($"    Plain total length    : {r.PlainHex.Length / 2} bytes");
			sb.AppendLine();
			sb.AppendLine("  Plain hex:");
			sb.AppendLine(Indent(WrapHex(r.PlainHex, 64), "    "));
			sb.AppendLine();

			DumpSignature(sb, r);

			sb.AppendLine("[6] FINAL CA RECORD");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine("  Field layout:");
			sb.AppendLine("    Header (fixed)          : 20");
			sb.AppendLine($"    Service Identifier      : {r.ServiceId}");
			sb.AppendLine($"    CA Public Key Length    : {r.LengthBytes:X4}   (= {r.LengthBytes} bytes, 2 B)");
			sb.AppendLine("    Pub Key Length Indicator: 01");
			sb.AppendLine("    Expo Length             : 01");
			sb.AppendLine($"    RID                     : {r.Rid}");
			sb.AppendLine($"    CA Pub Key Index        : {r.CaIndex}");
			sb.AppendLine("    CA Pub Key Modulus      : (full modulus, see [2])");
			sb.AppendLine($"    CA Exponent             : {r.ExponentHex}");
			sb.AppendLine($"    HASH                    : {r.HashHex}");
			sb.AppendLine("    Signature               : (see [5])");
			sb.AppendLine();
			sb.AppendLine($"  Final record length : {r.FinalHex.Length / 2} bytes");
			sb.AppendLine("  Final hex:");
			sb.AppendLine(Indent(WrapHex(r.FinalHex, 64), "    "));
			sb.AppendLine();

			DumpBase64(sb, r);
			DumpFooter(sb);
			return sb.ToString();
		}

		private static string BuildMasterCardDump(CaResult r)
		{
			var sb = new StringBuilder();
			DumpHeader(sb, r.Scheme.ToUpperInvariant());

			sb.AppendLine("[1] INPUTS");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine($"  Scheme                 : {r.Scheme}");
			sb.AppendLine($"  RID                    : {r.Rid}");
			sb.AppendLine($"  CA Index               : {r.CaIndex}");
			sb.AppendLine($"  Expiry (MMYY)          : {r.Expiry}   (= {FormatExpiry(r.Expiry)})");
			sb.AppendLine($"  CA Certificate Serial  : {r.CertSerial}");
			sb.AppendLine($"  Key Length             : {r.LengthBits} bits ({r.LengthBytes} bytes)");
			sb.AppendLine($"  Public Exponent        : {r.ExponentHex}");
			sb.AppendLine();

			DumpKeyPair(sb, r);
			DumpHash(sb, r,
				"SHA-1( 10 || RID || Expiry || CertSerial || 01 || 01 || KeyLen(1B) || 01 || Modulus || Exp )");

			sb.AppendLine("[4] PLAIN RECORD (pre-signing)");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine("  Field layout:");
			sb.AppendLine("    Header (fixed)          : 6A                      (1 B)");
			sb.AppendLine("    Fix Certificate Format  : 10                      (1 B)");
			sb.AppendLine($"    RID                     : {r.Rid}          (5 B)");
			sb.AppendLine($"    Expiry (MMYY)           : {r.Expiry}                    (2 B)");
			sb.AppendLine($"    CA Certificate Serial   : {r.CertSerial}                  (3 B)");
			sb.AppendLine("    Hash Algo Indicator     : 01                      (1 B)");
			sb.AppendLine("    Public Key Algo Id      : 01                      (1 B)");
			sb.AppendLine($"    CA Public Key Length    : {r.LengthBytes:X2}                      (1 B = {r.LengthBytes} bytes)");
			sb.AppendLine("    CA Public Exponent Len  : 01                      (1 B)");
			int leftBytes = (r.LengthBytes * 2 - 74) / 2;
			sb.AppendLine($"    PK Leftmost Portion     : {leftBytes} bytes  (mod_hex_len − 74)");
			sb.AppendLine($"    HASH                    : {r.HashHex}  (20 B)");
			sb.AppendLine("    Trailer (fixed)         : BC                      (1 B)");
			sb.AppendLine($"    Plain total length      : {r.PlainHex.Length / 2} bytes");
			sb.AppendLine();
			sb.AppendLine("  Plain hex:");
			sb.AppendLine(Indent(WrapHex(r.PlainHex, 64), "    "));
			sb.AppendLine();

			DumpSignature(sb, r);

			sb.AppendLine("[6] FINAL CA RECORD");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine("  Field layout:");
			sb.AppendLine($"    RID                     : {r.Rid}");
			sb.AppendLine($"    CA Index                : {r.CaIndex}");
			sb.AppendLine("    Pub Key Algo Indicator  : 01");
			sb.AppendLine($"    CA Public Key Length    : {r.LengthBytes:X2}   (= {r.LengthBytes} bytes, 1 B)");
			sb.AppendLine("    CA Public Exponent Len  : 01");
			sb.AppendLine("    CA Public Modulus       : (full modulus, see [2])");
			sb.AppendLine($"    CA Exponent             : {r.ExponentHex}");
			sb.AppendLine("    Signature               : (see [5])");
			sb.AppendLine();
			sb.AppendLine($"  Final record length : {r.FinalHex.Length / 2} bytes");
			sb.AppendLine("  Final hex:");
			sb.AppendLine(Indent(WrapHex(r.FinalHex, 64), "    "));
			sb.AppendLine();

			DumpBase64(sb, r);
			DumpFooter(sb);
			return sb.ToString();
		}

		// ── DUMP HELPERS (shared across schemes) ─────────────────────────
		private static void DumpHeader(StringBuilder sb, string scheme)
		{
			sb.AppendLine("════════════════════════════════════════════════════════════");
			sb.AppendLine($"  {scheme} CA KEY  —  CLEAR / INTERMEDIATE DATA DUMP");
			sb.AppendLine($"  Generated  : {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
			sb.AppendLine("════════════════════════════════════════════════════════════");
			sb.AppendLine();
		}

		private static void DumpKeyPair(StringBuilder sb, CaResult r)
		{
			sb.AppendLine("[2] GENERATED RSA KEY PAIR");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine($"  Key length (bytes) : {r.LengthBytes}");
			sb.AppendLine("  Public Modulus (N, big-endian hex):");
			sb.AppendLine(Indent(WrapHex(r.ModulusHex, 64), "    "));
			sb.AppendLine("  Private Exponent (D, big-endian hex):");
			sb.AppendLine(Indent(WrapHex(r.PrivateDHex, 64), "    "));
			sb.AppendLine($"  Public Exponent (E) : {r.ExponentHex}");
			sb.AppendLine();
		}

		private static void DumpHash(StringBuilder sb, CaResult r, string formula)
		{
			sb.AppendLine("[3] HASH COMPUTATION");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine($"  Formula : {formula}");
			sb.AppendLine("  Hash input (hex):");
			sb.AppendLine(Indent(WrapHex(r.HashInputHex, 64), "    "));
			sb.AppendLine($"  Hash (20 bytes) : {r.HashHex}");
			sb.AppendLine();
		}

		private static void DumpSignature(StringBuilder sb, CaResult r)
		{
			sb.AppendLine("[5] SIGNATURE  =  plain^D mod N   (raw RSA, no padding)");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine($"  Signature length : {r.EncryptedHex.Length / 2} bytes");
			sb.AppendLine("  Signature (hex):");
			sb.AppendLine(Indent(WrapHex(r.EncryptedHex, 64), "    "));
			sb.AppendLine();
		}

		private static void DumpBase64(StringBuilder sb, CaResult r)
		{
			sb.AppendLine("[7] BASE64  (for reference)");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine($"  File name : {r.FileName}");
			sb.AppendLine("  Content   :");
			sb.AppendLine(Indent(WrapHex(r.Base64, 64), "    "));
			sb.AppendLine();
		}

		private static void DumpFooter(StringBuilder sb)
		{
			sb.AppendLine("════════════════════════════════════════════════════════════");
			sb.AppendLine("  End of dump");
			sb.AppendLine("════════════════════════════════════════════════════════════");
		}

		// ── BIGINTEGER / HEX HELPERS ─────────────────────────────────────
		private static BigInteger ToBigIntBE(byte[] bigEndian) =>
			new BigInteger(bigEndian, isUnsigned: true, isBigEndian: true);

		private static string BigIntToFixedHex(BigInteger v, int byteLen)
		{
			byte[] raw = v.ToByteArray(isUnsigned: true, isBigEndian: true);
			if (raw.Length == byteLen) return BytesToHex(raw);
			if (raw.Length > byteLen)
				throw new InvalidOperationException(
					$"Value ({raw.Length} bytes) exceeds target width ({byteLen} bytes).");
			byte[] padded = new byte[byteLen];
			Buffer.BlockCopy(raw, 0, padded, byteLen - raw.Length, raw.Length);
			return BytesToHex(padded);
		}

		private static BigInteger ModInverse(BigInteger a, BigInteger m)
		{
			BigInteger g = ExtGcd(a, m, out BigInteger x, out _);
			if (g != 1) throw new ArgumentException("Modular inverse does not exist.");
			return ((x % m) + m) % m;
		}

		private static BigInteger ExtGcd(BigInteger a, BigInteger b,
										 out BigInteger x, out BigInteger y)
		{
			if (b == 0) { x = 1; y = 0; return a; }
			BigInteger g = ExtGcd(b, a % b, out BigInteger x1, out BigInteger y1);
			x = y1;
			y = x1 - (a / b) * y1;
			return g;
		}

		// ── INPUT FILTERS ────────────────────────────────────────────────
		private static void FilterDigits(KeyPressEventArgs e)
		{
			if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
		}

		private static void FilterHex(KeyPressEventArgs e)
		{
			if (char.IsControl(e.KeyChar)) return;
			char c = char.ToUpperInvariant(e.KeyChar);
			if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'))) e.Handled = true;
		}

		private static void ForceUpper(TextBox tb)
		{
			string upper = tb.Text.ToUpperInvariant();
			if (upper == tb.Text) return;
			int caret = tb.SelectionStart;
			tb.Text = upper;
			tb.SelectionStart = caret;
		}

		// ── MISC ─────────────────────────────────────────────────────────
		private static bool IsAllDigits(string s)
		{
			if (s.Length == 0) return false;
			foreach (char c in s) if (c < '0' || c > '9') return false;
			return true;
		}

		private static bool IsHex(string s)
		{
			if (s.Length == 0) return false;
			foreach (char c in s)
			{
				bool ok = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
				if (!ok) return false;
			}
			return true;
		}

		private static byte[] HexToBytes(string hex)
		{
			if ((hex.Length & 1) != 0)
				throw new ArgumentException("Hex string length must be even.");
			byte[] bytes = new byte[hex.Length / 2];
			for (int i = 0; i < bytes.Length; i++)
				bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
			return bytes;
		}

		private static string BytesToHex(byte[] bytes)
		{
			var sb = new StringBuilder(bytes.Length * 2);
			foreach (byte b in bytes) sb.Append(b.ToString("X2"));
			return sb.ToString();
		}

		private static string WrapHex(string hex, int groupLen)
		{
			var sb = new StringBuilder();
			for (int i = 0; i < hex.Length; i += groupLen)
			{
				int take = Math.Min(groupLen, hex.Length - i);
				sb.AppendLine(hex.Substring(i, take));
			}
			return sb.ToString().TrimEnd('\r', '\n');
		}

		private static string Indent(string text, string prefix)
		{
			var sb = new StringBuilder();
			foreach (var line in text.Split('\n'))
			{
				sb.Append(prefix);
				sb.Append(line.TrimEnd('\r'));
				sb.Append('\n');
			}
			return sb.ToString().TrimEnd('\n');
		}

		private static string FormatExpiry(string mmYy) =>
			$"{mmYy.Substring(0, 2)}/{mmYy.Substring(2, 2)}";
	}
}
