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
	public partial class IpkSigningForm : UserControl
	{
		private sealed class SchemeEntry
		{
			public string Name { get; set; } = "";
			public string Rid  { get; set; } = "";
		}

		private const string SelectPlaceholder = "-- Select --";
		private static readonly string[] AllowedExtensions = { ".inp", ".sip", ".bin" };
		private static readonly List<SchemeEntry> Schemes = LoadSchemes();

		public IpkSigningForm()
		{
			InitializeComponent();

			cboScheme.Items.Clear();
			cboScheme.Items.Add(SelectPlaceholder);
			foreach (var s in Schemes) cboScheme.Items.Add(s.Name);
			cboScheme.SelectedIndex = 0;
			cboScheme.SelectedIndexChanged += (s, e) => ClearSignInputs();

			btnBrowse.Click       += BtnBrowse_Click;
			btnBrowseCaKey.Click  += BtnBrowseCaKey_Click;
			btnSign.Click         += BtnSign_Click;
			btnClear.Click        += BtnClear_Click;
			lblSavedPath.LinkClicked += LblSavedPath_Click;

			txtCaIndex.KeyPress    += (s, e) => FilterHex(e);
			txtCaIndex.TextChanged += (s, e) => ForceUpper(txtCaIndex);

			InitCreateMode();
		}

		// ── BROWSE: IPK request ──────────────────────────────────────────
		private void BtnBrowse_Click(object sender, EventArgs e)
		{
			using var dlg = new OpenFileDialog
			{
				Title  = "Select IPK Request File",
				Filter = "IPK Request Files (*.inp;*.sip;*.bin)|*.inp;*.sip;*.bin",
				CheckFileExists = true,
				Multiselect = false
			};
			if (dlg.ShowDialog() != DialogResult.OK) return;

			string path = dlg.FileName;
			string ext  = Path.GetExtension(path).ToLowerInvariant();
			if (Array.IndexOf(AllowedExtensions, ext) < 0)
			{
				MessageBox.Show(
					"Only .inp, .sip, or .bin files are allowed.",
					"Unsupported File Type", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}

			txtRequestPath.Text = path;
		}

		// ── BROWSE: CA key pair file ─────────────────────────────────────
		private void BtnBrowseCaKey_Click(object sender, EventArgs e)
		{
			using var dlg = new OpenFileDialog
			{
				Title  = "Select CA Key Pair File",
				Filter = "CA Key Pair (*.txt)|*.txt|All Files|*.*",
				CheckFileExists = true,
				Multiselect = false
			};
			if (dlg.ShowDialog() == DialogResult.OK)
				txtCaKeyPath.Text = dlg.FileName;
		}

		// ── SIGN IPK ─────────────────────────────────────────────────────
		private void BtnSign_Click(object sender, EventArgs e)
		{
			if (!TryValidate(out var inputs, out string error))
			{
				MessageBox.Show(error, "Validation Failed",
					MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}

			// Only Visa is implemented — mirror CaCreatorForm's "not implemented" pattern.
			if (!string.Equals(inputs.Scheme, "Visa", StringComparison.OrdinalIgnoreCase))
			{
				MessageBox.Show(
					$"IPK signing for \"{inputs.Scheme}\" is not implemented yet.\n" +
					"Only Visa is currently supported.",
					"Not Implemented", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			Cursor = Cursors.WaitCursor;
			btnSign.Enabled = false;
			txtOutput.Clear();
			lblSavedPath.Text = "";
			lblSavedPath.Links.Clear();

			try
			{
				byte[] requestBytes = File.ReadAllBytes(inputs.RequestPath);
				var req = ParseIpkRequest(requestBytes);

				var caKey = ParseCaKeyPair(inputs.CaKeyPath);

				if (!string.Equals(caKey.Scheme, "Visa", StringComparison.OrdinalIgnoreCase))
					throw new InvalidDataException(
						$"CA key pair file is for scheme '{caKey.Scheme}', not Visa.");
				if (!string.Equals(caKey.CaIndex, inputs.CaIndex, StringComparison.OrdinalIgnoreCase))
					throw new InvalidDataException(
						$"CA key pair file is for CA Index '{caKey.CaIndex}', " +
						$"but you entered '{inputs.CaIndex}'.");

				var signed = SignVisaIpk(req, caKey, inputs.CaIndex);
				txtOutput.Text = FormatSigningOutput(req, signed, caKey);

				PromptAndSave(signed, req, inputs.CaIndex);
			}
			catch (Exception ex)
			{
				MessageBox.Show($"IPK signing failed:\n\n{ex.Message}",
					"Sign Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
			finally
			{
				Cursor = Cursors.Default;
				btnSign.Enabled = true;
			}
		}

		private void PromptAndSave(SignedIpk signed, IpkRequest req, string caIndexHex)
		{
			// Naming convention: <tracking#>.I<CAIndex>   e.g. "987654.I94"
			string trackingHex = BytesToHex(req.Tracking);
			string defaultName = $"{trackingHex}.I{caIndexHex.ToUpperInvariant()}";
			using var dlg = new SaveFileDialog
			{
				Title    = "Save Signed IPK",
				Filter   = "Signed IPK (*.I*)|*.I*|All Files|*.*",
				FileName = defaultName
			};
			if (dlg.ShowDialog() != DialogResult.OK) return;

			try
			{
				File.WriteAllBytes(dlg.FileName, signed.FinalBytes);
				string txtSidecar = dlg.FileName + ".txt";
				File.WriteAllText(txtSidecar, txtOutput.Text);

				lblSavedPath.Text = $"Saved → {dlg.FileName}  (click to open folder)";
				lblSavedPath.Links.Clear();
				string folder = Path.GetDirectoryName(dlg.FileName) ?? "";
				int linkStart = lblSavedPath.Text.IndexOf(dlg.FileName, StringComparison.Ordinal);
				if (linkStart >= 0)
					lblSavedPath.Links.Add(new LinkLabel.Link(linkStart, dlg.FileName.Length, folder));
			}
			catch (Exception ex)
			{
				MessageBox.Show($"Could not write signed IPK file:\n\n{ex.Message}",
					"Save Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		// ── CLEAR ────────────────────────────────────────────────────────
		private void BtnClear_Click(object sender, EventArgs e)
		{
			cboScheme.SelectedIndex = 0;
			ClearSignInputs();
			cboScheme.Focus();
		}

		// Empties every text box in Sign mode, plus the result they produced.
		// Also runs when the scheme changes, so a request file or CA key pair
		// chosen for one scheme is not signed under another.
		private void ClearSignInputs()
		{
			txtRequestPath.Clear();
			txtCaKeyPath.Clear();
			txtCaIndex.Clear();
			txtOutput.Clear();
			lblSavedPath.Text = "";
			lblSavedPath.Links.Clear();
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

		// ── VALIDATION ───────────────────────────────────────────────────
		private sealed class Inputs
		{
			public string Scheme       = "";
			public string Rid          = "";
			public string RequestPath  = "";
			public string CaKeyPath    = "";
			public string CaIndex      = "";
		}

		private bool TryValidate(out Inputs inputs, out string error)
		{
			inputs = new Inputs
			{
				Scheme      = cboScheme.SelectedItem?.ToString() ?? "",
				RequestPath = (txtRequestPath.Text ?? "").Trim(),
				CaKeyPath   = (txtCaKeyPath.Text   ?? "").Trim(),
				CaIndex     = (txtCaIndex.Text     ?? "").Trim().ToUpperInvariant()
			};
			error = "";
			var errors = new List<string>();

			string schemeName = inputs.Scheme;
			var schemeEntry = Schemes.FirstOrDefault(s => s.Name == schemeName);
			if (schemeEntry == null)
				errors.Add("• Please select a scheme from the dropdown.");
			else
				inputs.Rid = schemeEntry.Rid;

			if (string.IsNullOrEmpty(inputs.RequestPath))
				errors.Add("• Please browse and select an IPK request file.");
			else
			{
				string ext = Path.GetExtension(inputs.RequestPath).ToLowerInvariant();
				if (Array.IndexOf(AllowedExtensions, ext) < 0)
					errors.Add("• Request file must be a .inp, .sip, or .bin file.");
				else if (!File.Exists(inputs.RequestPath))
					errors.Add("• The selected request file no longer exists.");
			}

			if (string.IsNullOrEmpty(inputs.CaKeyPath))
				errors.Add("• Please browse and select the CA key pair file.");
			else if (!File.Exists(inputs.CaKeyPath))
				errors.Add("• The selected CA key pair file no longer exists.");

			if (inputs.CaIndex.Length != 2 || !IsHex(inputs.CaIndex))
				errors.Add("• CA Index must be exactly 2 hexadecimal characters.");

			if (errors.Count > 0)
			{
				error = "Please fix the following:\n\n" + string.Join("\n", errors);
				return false;
			}
			return true;
		}

		// ── REQUEST PARSING ─────────────────────────────────────────────
		// File layout (Visa IPK request):
		//   Header(1 = 0x22) | ModLen(1) | Modulus(ModLen)
		// | ExpLen(1)        | Exponent(ExpLen)
		// | Tracking#(3)     | Encrypted(ModLen)
		private sealed class IpkRequest
		{
			public byte   Header;
			public byte[] Modulus    = Array.Empty<byte>();
			public byte[] Exponent   = Array.Empty<byte>();
			public byte[] Tracking   = Array.Empty<byte>();
			public byte[] Encrypted  = Array.Empty<byte>();
			public byte[] Decrypted  = Array.Empty<byte>();
			public DecryptedRequest Inner = new();
		}

		// Decrypted plain layout (signed by IPK private key, recovered with IPK public key):
		//   Header(1 = 0x23) | ServiceID/RID(4) | CertFormat(1) | BIN(4)
		// | Expiry(2)        | Tracking#(3)     | HashAlgo(1)   | PKAlgo(1)
		// | IPKModLen(1)     | IPKExpLen(1)     | LeftmostMod(N-40) | Exp(ExpLen) | Hash(20)
		private sealed class DecryptedRequest
		{
			public byte   Header;
			public byte[] ServiceId  = Array.Empty<byte>();
			public byte   CertFormat;
			public byte[] Bin        = Array.Empty<byte>();
			public byte[] Expiry     = Array.Empty<byte>();
			public byte[] Tracking   = Array.Empty<byte>();
			public byte   HashAlgo;
			public byte   PkAlgo;
			public byte   IpkModLen;
			public byte   IpkExpLen;
			public byte[] EmbeddedHash = Array.Empty<byte>();
		}

		private static IpkRequest ParseIpkRequest(byte[] file)
		{
			if (file.Length < 7)
				throw new InvalidDataException("IPK request file is too small to be valid.");

			int p = 0;
			byte header = file[p++];
			if (header != 0x22)
				throw new InvalidDataException(
					$"IPK request header byte is 0x{header:X2}, expected 0x22.");

			int modLen = file[p++];
			if (modLen <= 0 || p + modLen > file.Length)
				throw new InvalidDataException("IPK request modulus length is invalid.");
			byte[] modulus = Slice(file, p, modLen);
			p += modLen;

			if (p >= file.Length) throw new InvalidDataException("IPK request truncated before exponent length.");
			int expLen = file[p++];
			if (expLen <= 0 || p + expLen > file.Length)
				throw new InvalidDataException("IPK request exponent length is invalid.");
			byte[] exp = Slice(file, p, expLen);
			p += expLen;

			if (p + 3 > file.Length) throw new InvalidDataException("IPK request truncated before tracking number.");
			byte[] tracking = Slice(file, p, 3);
			p += 3;

			if (p + modLen > file.Length)
				throw new InvalidDataException("IPK request truncated before encrypted block.");
			byte[] encrypted = Slice(file, p, modLen);
			p += modLen;

			// Recover plain via raw RSA: plain = encrypted^exp mod modulus
			BigInteger encInt = new(encrypted, isUnsigned: true, isBigEndian: true);
			BigInteger expInt = new(exp,       isUnsigned: true, isBigEndian: true);
			BigInteger modInt = new(modulus,   isUnsigned: true, isBigEndian: true);
			BigInteger plainInt = BigInteger.ModPow(encInt, expInt, modInt);
			byte[] decrypted = BigIntToFixedBytes(plainInt, modLen);

			var inner = ParseDecryptedRequest(decrypted, expLen);

			return new IpkRequest
			{
				Header    = header,
				Modulus   = modulus,
				Exponent  = exp,
				Tracking  = tracking,
				Encrypted = encrypted,
				Decrypted = decrypted,
				Inner     = inner
			};
		}

		private static DecryptedRequest ParseDecryptedRequest(byte[] dec, int expLen)
		{
			// Fixed-prefix length = 1+4+1+4+2+3+1+1+1+1 = 19, plus exp(expLen) and 20-byte hash.
			if (dec.Length < 19 + expLen + 20)
				throw new InvalidDataException("Decrypted IPK request is shorter than expected.");

			int p = 0;
			byte header = dec[p++];
			if (header != 0x23)
				throw new InvalidDataException(
					$"Decrypted header byte is 0x{header:X2}, expected 0x23.");

			byte[] svcId   = Slice(dec, p, 4); p += 4;
			byte   fmt     = dec[p++];
			byte[] bin     = Slice(dec, p, 4); p += 4;
			byte[] expiry  = Slice(dec, p, 2); p += 2;
			byte[] track   = Slice(dec, p, 3); p += 3;
			byte   hashAlg = dec[p++];
			byte   pkAlg   = dec[p++];
			byte   modLen  = dec[p++];
			byte   eLen    = dec[p++];

			// Last 20 bytes are the embedded hash; everything between is the leftmost
			// modulus portion + the exponent. We don't need them for re-signing.
			byte[] hash = Slice(dec, dec.Length - 20, 20);

			return new DecryptedRequest
			{
				Header       = header,
				ServiceId    = svcId,
				CertFormat   = fmt,
				Bin          = bin,
				Expiry       = expiry,
				Tracking     = track,
				HashAlgo     = hashAlg,
				PkAlgo       = pkAlg,
				IpkModLen    = modLen,
				IpkExpLen    = eLen,
				EmbeddedHash = hash
			};
		}

		// ── SIGNING ──────────────────────────────────────────────────────
		private sealed class SignedIpk
		{
			public string CertSerialHex = "";
			public string BinHex        = "";
			public string ExpiryHex     = "";
			public byte[] Hash          = Array.Empty<byte>();
			public byte[] Plain         = Array.Empty<byte>();
			public byte[] Signature     = Array.Empty<byte>();
			public byte[] FinalBytes    = Array.Empty<byte>();
			public byte[] Leftmost      = Array.Empty<byte>();
			public byte[] Remainder     = Array.Empty<byte>();
		}

		// Implements the algorithm in "Visa IPK Signing Logic.txt":
		//   Plain = 6A | Fmt | BIN | Expiry | CertSerial | HashAlgo | PKAlgo
		//         | IPKModLen | IPKExpLen | LeftmostMod | Hash | BC
		//   Hash  = SHA-1( everything in Plain *except* LeftmostMod, Hash and BC,
		//                  with the FULL IPK modulus substituted for LeftmostMod )
		//   Sig   = Plain ^ d_CA mod n_CA
		//   Final = 24 | ServiceID(=RID, 4 B) | BIN | CertSerial | RemLen
		//         | Remainder | IPKExpLen | CAExp | CAIndex | Sig
		private static SignedIpk SignVisaIpk(IpkRequest req, CaKeyPair caKey, string caIndexHex)
		{
			int caModLen = caKey.Modulus.Length;
			const int overhead = 36;       // 1+1+4+2+3+1+1+1+1 + 20 + 1
			int leftmostLen = caModLen - overhead;

			if (req.Modulus.Length < leftmostLen)
				throw new InvalidOperationException(
					$"IPK modulus ({req.Modulus.Length} B) is smaller than the required " +
					$"leftmost portion ({leftmostLen} B = CA modulus {caModLen} − {overhead}).");

			byte[] leftmost  = Slice(req.Modulus, 0, leftmostLen);
			byte[] remainder = Slice(req.Modulus, leftmostLen, req.Modulus.Length - leftmostLen);

			// 6-decimal-digit serial (matches Visa CA convention used elsewhere).
			string certSerialDec = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
			byte[] certSerial    = HexToBytes(certSerialDec);   // valid hex (0–9 only) → 3 bytes

			byte ipkModLen = (byte)req.Modulus.Length;
			byte ipkExpLen = (byte)req.Exponent.Length;

			byte[] fixedPrefix = new byte[]
			{
				0x6A,
				req.Inner.CertFormat
			};

			// Hash input uses the FULL IPK modulus (not the leftmost portion).
			byte[] hashInput = ConcatBytes(
				fixedPrefix,
				req.Inner.Bin,
				req.Inner.Expiry,
				certSerial,
				new[] { req.Inner.HashAlgo, req.Inner.PkAlgo, ipkModLen, ipkExpLen },
				req.Modulus
			);
			byte[] hash = SHA1.HashData(hashInput);

			byte[] plain = ConcatBytes(
				fixedPrefix,
				req.Inner.Bin,
				req.Inner.Expiry,
				certSerial,
				new[] { req.Inner.HashAlgo, req.Inner.PkAlgo, ipkModLen, ipkExpLen },
				leftmost,
				hash,
				new byte[] { 0xBC }
			);

			if (plain.Length != caModLen)
				throw new InvalidOperationException(
					$"Internal error: plain length {plain.Length} != CA modulus length {caModLen}.");

			BigInteger plainInt = new(plain,         isUnsigned: true, isBigEndian: true);
			BigInteger nCa      = new(caKey.Modulus, isUnsigned: true, isBigEndian: true);
			BigInteger dCa      = new(caKey.PrivateD, isUnsigned: true, isBigEndian: true);
			BigInteger sigInt   = BigInteger.ModPow(plainInt, dCa, nCa);
			byte[] signature    = BigIntToFixedBytes(sigInt, caModLen);

			byte caIndexByte = (byte)Convert.ToInt32(caIndexHex, 16);

			byte[] finalBytes = ConcatBytes(
				new byte[] { 0x24 },
				req.Inner.ServiceId,
				req.Inner.Bin,
				certSerial,
				new[] { (byte)remainder.Length },
				remainder,
				new[] { ipkExpLen },
				caKey.PublicExponent,
				new[] { caIndexByte },
				signature
			);

			return new SignedIpk
			{
				CertSerialHex = certSerialDec,
				BinHex        = BytesToHex(req.Inner.Bin),
				ExpiryHex     = BytesToHex(req.Inner.Expiry),
				Hash          = hash,
				Plain         = plain,
				Signature     = signature,
				FinalBytes    = finalBytes,
				Leftmost      = leftmost,
				Remainder     = remainder
			};
		}

		// ── CA KEY PAIR FILE PARSING ─────────────────────────────────────
		// Mirrors the format produced by CaCreatorForm.BuildKeyPairDump.
		private sealed class CaKeyPair
		{
			public string Scheme         = "";
			public string Rid            = "";
			public string CaIndex        = "";
			public string Expiry         = "";
			public byte[] Modulus        = Array.Empty<byte>();
			public byte[] PrivateD       = Array.Empty<byte>();
			public byte[] PublicExponent = Array.Empty<byte>();
		}

		private static CaKeyPair ParseCaKeyPair(string path)
		{
			var lines = File.ReadAllLines(path);
			string scheme = "", rid = "", caIdx = "", expiry = "", expHex = "";
			var mod = new StringBuilder();
			var prv = new StringBuilder();

			// Section markers in the file: PUBLIC_MODULUS:, PRIVATE_EXPONENT:
			int section = 0;   // 0 = headers, 1 = modulus body, 2 = private body
			foreach (var raw in lines)
			{
				string line = raw.Trim();
				if (line.Length == 0 || line.StartsWith("#")) continue;

				if (line.Equals("PUBLIC_MODULUS:", StringComparison.OrdinalIgnoreCase))
				{ section = 1; continue; }
				if (line.Equals("PRIVATE_EXPONENT:", StringComparison.OrdinalIgnoreCase))
				{ section = 2; continue; }

				if (section == 0)
				{
					int eq = line.IndexOf('=');
					if (eq <= 0) continue;
					string key = line.Substring(0, eq).Trim();
					string val = line.Substring(eq + 1).Trim();
					switch (key.ToUpperInvariant())
					{
						case "SCHEME":          scheme = val; break;
						case "RID":             rid    = val.ToUpperInvariant(); break;
						case "CA_INDEX":        caIdx  = val.ToUpperInvariant(); break;
						case "EXPIRY_MMYY":     expiry = val; break;
						case "PUBLIC_EXPONENT": expHex = val.ToUpperInvariant(); break;
					}
				}
				else if (section == 1) mod.Append(line);
				else if (section == 2) prv.Append(line);
			}

			if (mod.Length == 0 || prv.Length == 0 || string.IsNullOrEmpty(expHex))
				throw new InvalidDataException(
					"CA key pair file is missing PUBLIC_MODULUS, PRIVATE_EXPONENT, or PUBLIC_EXPONENT.");

			byte[] modBytes = HexToBytes(mod.ToString());
			byte[] prvBytes = HexToBytes(prv.ToString());
			if (prvBytes.Length != modBytes.Length)
			{
				// Right-align the private exponent into modulus-width buffer (BigInts may
				// drop leading zeros when serialised).
				byte[] padded = new byte[modBytes.Length];
				if (prvBytes.Length > modBytes.Length)
					throw new InvalidDataException("Private exponent is longer than the modulus.");
				Buffer.BlockCopy(prvBytes, 0, padded, modBytes.Length - prvBytes.Length, prvBytes.Length);
				prvBytes = padded;
			}

			return new CaKeyPair
			{
				Scheme         = scheme,
				Rid            = rid,
				CaIndex        = caIdx,
				Expiry         = expiry,
				Modulus        = modBytes,
				PrivateD       = prvBytes,
				PublicExponent = HexToBytes(expHex.Length % 2 == 0 ? expHex : "0" + expHex)
			};
		}

		// ── OUTPUT FORMATTING ────────────────────────────────────────────
		private static string FormatSigningOutput(IpkRequest req, SignedIpk signed, CaKeyPair caKey)
		{
			var sb = new StringBuilder();
			sb.AppendLine("════  VISA IPK SIGNING  ═══════════════════════════════");
			sb.AppendLine();
			sb.AppendLine("[1] PARSED IPK REQUEST FILE");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine($"  Header                : {req.Header:X2}");
			sb.AppendLine($"  IPK Modulus Length    : {req.Modulus.Length:X2}   ({req.Modulus.Length} bytes)");
			sb.AppendLine("  IPK Modulus           :");
			sb.AppendLine(Indent(WrapHex(BytesToHex(req.Modulus), 64), "    "));
			sb.AppendLine($"  IPK Exponent Length   : {req.Exponent.Length:X2}");
			sb.AppendLine($"  IPK Exponent          : {BytesToHex(req.Exponent)}");
			sb.AppendLine($"  Tracking #            : {BytesToHex(req.Tracking)}");
			sb.AppendLine("  Encrypted (signed):");
			sb.AppendLine(Indent(WrapHex(BytesToHex(req.Encrypted), 64), "    "));
			sb.AppendLine();

			sb.AppendLine("[2] DECRYPTED REQUEST  (= encrypted ^ E mod IPK-modulus)");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine("  Decrypted (recovered plain):");
			sb.AppendLine(Indent(WrapHex(BytesToHex(req.Decrypted), 64), "    "));
			sb.AppendLine($"  Header                : {req.Inner.Header:X2}");
			sb.AppendLine($"  Service Identifier    : {BytesToHex(req.Inner.ServiceId)}");
			sb.AppendLine($"  Certificate Format    : {req.Inner.CertFormat:X2}");
			sb.AppendLine($"  BIN                   : {BytesToHex(req.Inner.Bin)}");
			sb.AppendLine($"  IPK Expiry (MMYY)     : {BytesToHex(req.Inner.Expiry)}");
			sb.AppendLine($"  Tracking #            : {BytesToHex(req.Inner.Tracking)}");
			sb.AppendLine($"  Hash Algorithm        : {req.Inner.HashAlgo:X2}");
			sb.AppendLine($"  PK Algorithm Id       : {req.Inner.PkAlgo:X2}");
			sb.AppendLine($"  IPK Modulus Length    : {req.Inner.IpkModLen:X2}");
			sb.AppendLine($"  IPK Exponent Length   : {req.Inner.IpkExpLen:X2}");
			sb.AppendLine($"  Embedded Hash         : {BytesToHex(req.Inner.EmbeddedHash)}");
			sb.AppendLine();

			sb.AppendLine("[3] CA KEY PAIR (used to sign)");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine($"  Scheme                : {caKey.Scheme}");
			sb.AppendLine($"  CA Index              : {caKey.CaIndex}");
			sb.AppendLine($"  RID                   : {caKey.Rid}");
			sb.AppendLine($"  CA Expiry (MMYY)      : {caKey.Expiry}");
			sb.AppendLine($"  CA Modulus Length     : {caKey.Modulus.Length} bytes");
			sb.AppendLine($"  CA Public Exponent    : {BytesToHex(caKey.PublicExponent)}");
			sb.AppendLine();

			sb.AppendLine("[4] SIGNING PLAIN  (built from request + CA modulus length)");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine($"  Auto-generated Cert#  : {signed.CertSerialHex}");
			sb.AppendLine($"  Leftmost length       : {signed.Leftmost.Length} bytes");
			sb.AppendLine($"  Remainder length      : {signed.Remainder.Length} bytes  (0x{signed.Remainder.Length:X2})");
			sb.AppendLine($"  Hash (SHA-1)          : {BytesToHex(signed.Hash)}");
			sb.AppendLine("  Plain (hex):");
			sb.AppendLine(Indent(WrapHex(BytesToHex(signed.Plain), 64), "    "));
			sb.AppendLine();

			sb.AppendLine("[5] SIGNATURE  =  plain ^ d_CA mod n_CA");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine(Indent(WrapHex(BytesToHex(signed.Signature), 64), "    "));
			sb.AppendLine();

			sb.AppendLine("[6] FINAL SIGNED IPK RECORD");
			sb.AppendLine("-------------------------------------------------------------");
			sb.AppendLine("  Layout: 24 | ServiceID(4) | BIN(4) | CertSerial(3) | RemLen(1)");
			sb.AppendLine("        | Remainder | IPKExpLen(1) | CAExp | CAIndex(1) | Signature");
			sb.AppendLine($"  Total length          : {signed.FinalBytes.Length} bytes");
			sb.AppendLine("  Final (hex):");
			sb.AppendLine(Indent(WrapHex(BytesToHex(signed.FinalBytes), 64), "    "));
			sb.AppendLine();
			sb.AppendLine("Use the Save dialog to write the binary record to disk.");
			return sb.ToString();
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

		// ── INPUT FILTERS / HEX HELPERS ──────────────────────────────────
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

		private static byte[] Slice(byte[] src, int offset, int count)
		{
			byte[] dst = new byte[count];
			Buffer.BlockCopy(src, offset, dst, 0, count);
			return dst;
		}

		private static byte[] ConcatBytes(params byte[][] parts)
		{
			int total = 0;
			foreach (var p in parts) total += p.Length;
			byte[] result = new byte[total];
			int offset = 0;
			foreach (var p in parts)
			{
				Buffer.BlockCopy(p, 0, result, offset, p.Length);
				offset += p.Length;
			}
			return result;
		}

		// Right-aligns a BigInteger into a fixed-width unsigned big-endian buffer.
		private static byte[] BigIntToFixedBytes(BigInteger v, int byteLen)
		{
			byte[] raw = v.ToByteArray(isUnsigned: true, isBigEndian: true);
			if (raw.Length == byteLen) return raw;
			if (raw.Length > byteLen)
				throw new InvalidOperationException(
					$"Value ({raw.Length} B) exceeds target width ({byteLen} B).");
			byte[] padded = new byte[byteLen];
			Buffer.BlockCopy(raw, 0, padded, byteLen - raw.Length, raw.Length);
			return padded;
		}
	}
}
