using System;
using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace TLV_Parser
{
	public partial class DataValidatorForm : UserControl
	{
		private static Color OkColor   => Theme.Fg(Theme.Status.Pass);
		private static Color FailColor => Theme.Fg(Theme.Status.Fail);
		private static Color MutedText => Theme.P.InkMuted;

		// 6 derived halves × 8 bytes = 48 bytes = 96 hex chars
		private const int Expected8000HexLen = 96;

		public DataValidatorForm()
		{
			InitializeComponent();

			btnValidate.Click += BtnValidate_Click;
			btnGenerate.Click += BtnGenerate_Click;
			btnClear.Click    += BtnClear_Click;

			// Auto-uppercase hex fields
			txtImkKey.TextChanged   += (s, e) => ForceUpper(txtImkKey);
			txt8000Data.TextChanged += (s, e) => ForceUpper(txt8000Data);

			// Restrict input characters
			txtPan.KeyPress      += (s, e) => FilterDigits(e);
			txtPanSeq.KeyPress   += (s, e) => FilterDigits(e);
			txtImkKey.KeyPress   += (s, e) => FilterHex(e);
			txt8000Data.KeyPress += (s, e) => FilterHex(e);
		}

		private bool lastWasGenerate;

		private void RerunLast()
		{
			if (lastWasGenerate) BtnGenerate_Click(this, EventArgs.Empty);
			else BtnValidate_Click(this, EventArgs.Empty);
		}

		private void BtnGenerate_Click(object sender, EventArgs e)
		{
			lastWasGenerate = true;
			string pan    = (txtPan.Text    ?? "").Trim();
			string panSeq = (txtPanSeq.Text ?? "").Trim();
			string imkKey = (txtImkKey.Text ?? "").Trim().ToUpperInvariant();

			txtResult.Clear();
			txtResult.SuspendLayout();

			AppendLine("DGI 8000 GENERATION RESULT", MutedText, bold: true);
			AppendLine(new string('─', 60), MutedText);
			AppendLine("", MutedText);

			bool panLengthOk = pan.Length == 16 && IsAllDigits(pan);
			bool panLuhnOk   = panLengthOk && LuhnCheck(pan);
			if (!panLengthOk)
				WriteResult("PAN", pan, false, "PAN must be exactly 16 numeric characters");
			else if (!panLuhnOk)
				WriteResult("PAN", pan, false, "Invalid PAN (failed Luhn check)");
			else
				WriteResult("PAN", pan, true, "PAN Verified");

			bool seqOk = panSeq.Length == 2 && IsAllDigits(panSeq);
			WriteResult("PAN Sequence", panSeq, seqOk,
				seqOk ? "PAN Sequence Valid" : "PAN Sequence must be exactly 2 numeric characters");

			bool imkOk = (imkKey.Length == 32 || imkKey.Length == 48) && IsHex(imkKey);
			WriteResult("IMK Key", imkKey, imkOk,
				imkOk ? $"IMK Key Valid ({imkKey.Length} hex chars)" : "IMK Key must be 32 or 48 hexadecimal characters");

			AppendLine(new string('─', 60), MutedText);
			if (!panLuhnOk || !seqOk || !imkOk)
			{
				AppendLine("Cannot generate — fix PAN, PAN Sequence, and IMK Key first", FailColor, bold: true);
			}
			else
			{
				try
				{
					string generated = Generate8000Data(pan, panSeq, imkKey);
					txt8000Data.Text = generated;
					AppendLine("Generated DGI 8000 Data:", MutedText, bold: true);
					AppendLine("  AC  UDK : " + generated.Substring(0, 32), OkColor);
					AppendLine("  MAC UDK : " + generated.Substring(32, 32), OkColor);
					AppendLine("  ENC UDK : " + generated.Substring(64, 32), OkColor);
					AppendLine("", MutedText);
					AppendLine("  " + generated, OkColor, bold: true);
					AppendLine("", MutedText);
					AppendLine("Copied into the DGI 8000 data field.", MutedText);
				}
				catch (Exception ex)
				{
					AppendLine($"8000 generation failed: {ex.Message}", FailColor, bold: true);
				}
			}

			txtResult.SelectionStart = 0;
			txtResult.ResumeLayout();
		}

		private void BtnValidate_Click(object sender, EventArgs e)
		{
			lastWasGenerate = false;
			string pan       = (txtPan.Text       ?? "").Trim();
			string panSeq    = (txtPanSeq.Text    ?? "").Trim();
			string imkKey    = (txtImkKey.Text    ?? "").Trim().ToUpperInvariant();
			string data8000  = System.Text.RegularExpressions.Regex.Replace(txt8000Data.Text ?? "", @"\s+", "").ToUpperInvariant();

			txtResult.Clear();
			txtResult.SuspendLayout();

			AppendLine("DATA VALIDATION RESULT", MutedText, bold: true);
			AppendLine(new string('─', 60), MutedText);
			AppendLine("", MutedText);

			// PAN
			bool panLengthOk = pan.Length == 16 && IsAllDigits(pan);
			bool panLuhnOk   = panLengthOk && LuhnCheck(pan);
			if (!panLengthOk)
				WriteResult("PAN", pan, false, "PAN must be exactly 16 numeric characters");
			else if (!panLuhnOk)
				WriteResult("PAN", pan, false, "Invalid PAN (failed Luhn check)");
			else
				WriteResult("PAN", pan, true, "PAN Verified");

			// PAN Sequence
			bool seqOk = panSeq.Length == 2 && IsAllDigits(panSeq);
			WriteResult("PAN Sequence", panSeq, seqOk,
				seqOk ? "PAN Sequence Valid"
					  : "PAN Sequence must be exactly 2 numeric characters");

			// IMK Key
			bool imkLenOk = imkKey.Length == 32 || imkKey.Length == 48;
			bool imkOk    = imkLenOk && IsHex(imkKey);
			WriteResult("IMK Key", imkKey, imkOk,
				imkOk ? $"IMK Key Valid ({imkKey.Length} hex chars)"
					  : "IMK Key must be 32 or 48 hexadecimal characters");

			// 8000 Data — generate from PAN+PSN+IMK and compare with provided value.
			bool data8000Ok = false;
			string data8000Detail;
			string generated = "";

			if (!panLuhnOk || !seqOk || !imkOk)
			{
				data8000Detail = "Cannot validate — fix PAN, PAN Sequence, and IMK Key first";
			}
			else if (string.IsNullOrEmpty(data8000))
			{
				data8000Detail = "8000 Data is empty";
			}
			else if (!IsHex(data8000))
			{
				data8000Detail = "8000 Data must contain only hexadecimal characters";
			}
			else
			{
				try
				{
					generated = Generate8000Data(pan, panSeq, imkKey);
					if (string.Equals(data8000, generated, StringComparison.OrdinalIgnoreCase))
					{
						data8000Ok = true;
						data8000Detail = "8000 Data is correct";
					}
					else
					{
						data8000Detail = "8000 Data is wrong";
					}
				}
				catch (Exception ex)
				{
					data8000Detail = $"8000 generation failed: {ex.Message}";
				}
			}
			WriteResult("8000 Data", data8000, data8000Ok, data8000Detail);

			// Show the generated reference value when relevant.
			if (!string.IsNullOrEmpty(generated))
			{
				AppendLine("Expected 8000 Data (derived from PAN + PAN Sequence + IMK Key):",
					MutedText, bold: true);
				AppendLine("  " + generated, data8000Ok ? OkColor : FailColor);
				AppendLine("", MutedText);
			}

			AppendLine(new string('─', 60), MutedText);
			bool allOk = panLuhnOk && seqOk && imkOk && data8000Ok;
			AppendLine(allOk ? "ALL VALIDATIONS PASSED" : "ONE OR MORE VALIDATIONS FAILED",
				allOk ? OkColor : FailColor, bold: true);

			txtResult.SelectionStart = 0;
			txtResult.ResumeLayout();
		}

		private void BtnClear_Click(object sender, EventArgs e)
		{
			txtPan.Clear();
			txtPanSeq.Clear();
			txtImkKey.Clear();
			txt8000Data.Clear();
			txtResult.Clear();
			txtPan.Focus();
		}

		// ── RESULT WRITER ───────────────────────────────────────────────
		private void WriteResult(string field, string value, bool ok, string detail)
		{
			AppendLine(field, MutedText, bold: true);
			AppendLine($"  Input : {(string.IsNullOrEmpty(value) ? "(empty)" : value)}", MutedText);
			Append("  Status: ", MutedText);
			Append(ok ? "PASS  " : "FAIL  ", ok ? OkColor : FailColor, bold: true);
			AppendLine(detail, ok ? OkColor : FailColor);
			AppendLine("", MutedText);
		}

		private void Append(string text, Color color, bool bold = false)
		{
			txtResult.SelectionStart = txtResult.TextLength;
			txtResult.SelectionLength = 0;
			txtResult.SelectionColor = color;
			txtResult.SelectionFont = new Font(txtResult.Font,
				bold ? FontStyle.Bold : FontStyle.Regular);
			txtResult.AppendText(text);
		}

		private void AppendLine(string text, Color color, bool bold = false)
		{
			Append(text + Environment.NewLine, color, bold);
		}

		// ── 8000 DATA GENERATION (UDK derivation, EMV Book 2 A.1.4.1) ───
		// Output layout (96 hex / 48 bytes):
		//   UDK_A || UDK_B || MAC_UDK_A || MAC_UDK_B || ENC_UDK_A || ENC_UDK_B
		private static string Generate8000Data(string pan, string panSeq, string imkKeyHex)
		{
			return DeriveUdk(pan, panSeq, imkKeyHex, "UDK_A")
				 + DeriveUdk(pan, panSeq, imkKeyHex, "UDK_B")
				 + DeriveUdk(pan, panSeq, imkKeyHex, "MAC_UDK_A")
				 + DeriveUdk(pan, panSeq, imkKeyHex, "MAC_UDK_B")
				 + DeriveUdk(pan, panSeq, imkKeyHex, "ENC_UDK_A")
				 + DeriveUdk(pan, panSeq, imkKeyHex, "ENC_UDK_B");
		}

		// Derive a single 8-byte UDK half (16 hex chars) with odd parity.
		// Suffix _A → encrypt PAN-based input; _B → encrypt the XOR'd input.
		private static string DeriveUdk(string pan, string panSeq, string keyHex, string nodeName)
		{
			if (string.IsNullOrEmpty(pan) || pan.Length < 14)
				throw new ArgumentException("PAN must be at least 14 digits.");

			string panSeqPadded = (panSeq ?? "0").PadLeft(2, '0');
			string input2Hex = pan.Substring(pan.Length - 14, 14) + panSeqPadded;
			byte[] input2 = HexToBytes(input2Hex);

			byte[] input1 = new byte[8];
			for (int i = 0; i < 8; i++) input1[i] = (byte)(input2[i] ^ 0xFF);

			byte[] dataToEncrypt;
			if (nodeName.EndsWith("_A"))
			{
				dataToEncrypt = input2;
			}
			else if (nodeName.EndsWith("_B"))
			{
				dataToEncrypt = input1;
			}
			else
			{
				dataToEncrypt = new byte[16];
				Buffer.BlockCopy(input2, 0, dataToEncrypt, 0, 8);
				Buffer.BlockCopy(input1, 0, dataToEncrypt, 8, 8);
			}

			byte[] encrypted = TripleDesEcbEncrypt(dataToEncrypt, HexToBytes(keyHex));
			byte[] adjusted  = ApplyOddParity(encrypted);
			return BytesToHex(adjusted);
		}

		// 3DES-ECB, no padding. Normalizes 8-byte → K‖K (16-byte EDE2).
		private static byte[] TripleDesEcbEncrypt(byte[] data, byte[] keyBytes)
		{
			byte[] key = keyBytes.Length switch
			{
				8  => Concat(keyBytes, keyBytes),
				16 => keyBytes,
				24 => keyBytes,
				_  => throw new ArgumentException(
						$"Invalid DES key length: {keyBytes.Length} bytes")
			};

			using var tdes = TripleDES.Create();
			tdes.Mode    = CipherMode.ECB;
			tdes.Padding = PaddingMode.None;
			tdes.Key     = key;
			using var enc = tdes.CreateEncryptor();
			return enc.TransformFinalBlock(data, 0, data.Length);
		}

		// Set each byte's LSB so the byte has an odd number of 1-bits.
		private static byte[] ApplyOddParity(byte[] keyBytes)
		{
			byte[] adjusted = new byte[keyBytes.Length];
			for (int i = 0; i < keyBytes.Length; i++)
			{
				byte b = (byte)(keyBytes[i] & 0xFE);
				int bitCount = 0;
				byte temp = b;
				while (temp != 0)
				{
					bitCount += temp & 1;
					temp >>= 1;
				}
				if (bitCount % 2 == 0) b |= 0x01;
				adjusted[i] = b;
			}
			return adjusted;
		}

		// ── VALIDATION HELPERS ──────────────────────────────────────────
		private static bool IsAllDigits(string s)
		{
			if (string.IsNullOrEmpty(s)) return false;
			foreach (char c in s) if (c < '0' || c > '9') return false;
			return true;
		}

		private static bool IsHex(string s)
		{
			if (string.IsNullOrEmpty(s)) return false;
			foreach (char c in s)
			{
				bool ok = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
				if (!ok) return false;
			}
			return true;
		}

		private static bool LuhnCheck(string digits)
		{
			if (string.IsNullOrEmpty(digits)) return false;
			int sum = 0;
			bool alt = false;
			for (int i = digits.Length - 1; i >= 0; i--)
			{
				char c = digits[i];
				if (c < '0' || c > '9') return false;
				int d = c - '0';
				if (alt)
				{
					d *= 2;
					if (d > 9) d -= 9;
				}
				sum += d;
				alt = !alt;
			}
			return sum % 10 == 0;
		}

		// ── HEX HELPERS ─────────────────────────────────────────────────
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

		private static byte[] Concat(byte[] a, byte[] b)
		{
			byte[] r = new byte[a.Length + b.Length];
			Buffer.BlockCopy(a, 0, r, 0, a.Length);
			Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
			return r;
		}

		// ── INPUT FILTERS ───────────────────────────────────────────────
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
	}
}
