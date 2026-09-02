using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TLV_Parser
{
	public class EmvTlvParser
	{
		// ── TLV DATA MODEL ───────────────────────────────────────────────
		public class TlvData
		{
			public string Tag { get; set; }
			public string TagName { get; set; }
			public int Length { get; set; }
			public string Value { get; set; }
			public string Dgi { get; set; }
			public string Section { get; set; }
			public int Depth { get; set; }
			public List<TlvData> Children { get; set; } = new List<TlvData>();
		}

		// ── CONSTANTS (loaded from EmvTagConfig.json — see EmvTagConfig) ──
		public readonly string[] SpecialDGIs = EmvTagConfig.Current.SpecialDGIs;

		private readonly string[] _asciiTags = EmvTagConfig.Current.AsciiTags;
		private readonly string[] _dateTags = EmvTagConfig.Current.DateTags;
		private readonly string[] _panTags = EmvTagConfig.Current.PanTags;
		private readonly string[] _countryTags = EmvTagConfig.Current.CountryTags;
		private readonly string[] _currencyTags = EmvTagConfig.Current.CurrencyTags;

		// ── PUBLIC: PARSE EMV DATA ────────────────────────────────────────
		public List<TlvData> ParseEmvData(string emvData)
		{
			var result = new List<TlvData>();
			if (string.IsNullOrWhiteSpace(emvData))
				return result;

			// ── Split into sections BEFORE stripping markers ──────────────────
			var sectionBlocks = SplitIntoSections(emvData);

			foreach (var (sectionName, sectionData) in sectionBlocks)
			{
				string cleaned = sectionData.Trim();
				if (string.IsNullOrEmpty(cleaned)) continue;

				// ── ORIGINAL logic below — completely unchanged ───────────────
				if (!IsValidHex(cleaned, '~', '-'))
					throw new ArgumentException(
						"Input contains invalid characters. Only hex and separators (~, -) are allowed.");

				string[] sections = cleaned.Split(
					new[] { '~', '-' }, StringSplitOptions.RemoveEmptyEntries);

				foreach (var section in sections)
				{
					string dgi;
					string tlvData;

					var parts = section.Split(new[] { '~', '-' }, 2, StringSplitOptions.None);
					if (parts.Length > 1)
					{
						dgi = parts[0];
						tlvData = parts[1];
					}
					else
					{
						if (section.Length < 4)
							throw new ArgumentException(
								$"Invalid section: Too short to extract DGI in '{section}'.");

						dgi = section.Substring(0, 4);
						tlvData = section.Length > 4 ? section.Substring(4) : "";
					}

					if (string.IsNullOrEmpty(dgi) || !IsValidHex(dgi))
						throw new ArgumentException(
							$"Invalid DGI: '{dgi}' contains non-hexadecimal characters.");

					bool isSpecialDGI = Array.Exists(SpecialDGIs, s => s == dgi);
					if (isSpecialDGI)
					{
						tlvData = section;
					}
					else if (tlvData.StartsWith("81"))
					{
						tlvData = tlvData.Substring(4);
					}
					else if (tlvData.StartsWith("8200"))
					{
						tlvData = tlvData.Substring(6);
					}
					else
					{
						tlvData = tlvData.Substring(2);
					}

					// Pass sectionName so TlvData.Section is set correctly
					var tlvList = ParseTlv(tlvData, dgi, sectionName, depth: 0);
					result.AddRange(tlvList);
				}
			}

			return result;
		}
		
		private List<(string Name, string Data)> SplitIntoSections(string raw)
		{
			var sections = new List<(string, string)>();
			var markers = new[] { "XEMV", "XPSE", "PPSE" };

			var found = new List<(int Index, string Name)>();
			foreach (var m in markers)
			{
				int pos = raw.IndexOf(m, StringComparison.OrdinalIgnoreCase);
				if (pos >= 0)
					found.Add((pos, m));
			}

			found = found.OrderBy(f => f.Index).ToList();

			// No markers found — treat entire input as DATA
			if (found.Count == 0)
			{
				sections.Add(("DATA", raw));
				return sections;
			}

			for (int i = 0; i < found.Count; i++)
			{
				int start = found[i].Index + found[i].Name.Length;
				int end = (i + 1 < found.Count) ? found[i + 1].Index : raw.Length;
				string blockData = raw.Substring(start, end - start).Trim();
				sections.Add((found[i].Name, blockData));
			}

			return sections;
		}
		

		// ── PRIVATE: CORE TLV PARSER (recursive) ─────────────────────────
		private List<TlvData> ParseTlv(string data, string dgi,
										string section, int depth)
		{
			var tlvList = new List<TlvData>();
			int index = 0;
			bool isSpecial = Array.Exists(SpecialDGIs, s => s == dgi);

			// Special DGIs — treat entire block as one record
			if (isSpecial)
			{
				if (data.Length < 6) return tlvList;

				int len = Convert.ToInt32(data.Substring(4, 2), 16);
				string val = data.Length >= 6 + len * 2
					? data.Substring(6, len * 2)
					: data.Substring(6);

				tlvList.Add(new TlvData
				{
					Tag = dgi,
					TagName = GetTagName(dgi),
					Length = len,
					Value = val,
					Dgi = dgi,
					Section = section,
					Depth = depth
				});
				return tlvList;
			}

			while (index < data.Length)
			{
				// ── Read Tag ─────────────────────────────────────────────
				if (index + 2 > data.Length) break;

				string tag = data.Substring(index, 2);

				if (!IsValidHex(tag))
					throw new ArgumentException(
						$"Non-hex tag '{tag}' at index {index}, DGI {dgi}");

				index += 2;

				// Multi-byte tag (last 5 bits of first byte = 11111)
				if ((Convert.ToInt32(tag, 16) & 0x1F) == 0x1F)
				{
					if (index + 2 > data.Length)
						throw new ArgumentException(
							$"Incomplete multi-byte tag at index {index - 2}, DGI {dgi}");

					string nextByte = data.Substring(index, 2);
					if (!IsValidHex(nextByte))
						throw new ArgumentException(
							$"Non-hex byte '{nextByte}' in multi-byte tag, DGI {dgi}");

					tag += nextByte;
					index += 2;
				}

				// ── Special tag: 9F26 ────────────────────────────────────
				if (tag == "9F26")
				{
					if (index - 4 + 18 > data.Length) break;

					string block = data.Substring(index - 4, 18);
					index += 14;

					tlvList.Add(new TlvData
					{
						Tag = "9F26",
						TagName = "Application Cryptogram",
						Length = 8,
						Value = block,
						Dgi = dgi,
						Section = section,
						Depth = depth
					});
					continue;
				}

				// ── Special tag: 9F4B ────────────────────────────────────
				if (tag == "9F4B")
				{
					if (index + 4 > data.Length) break;

					string val = data.Substring(index, 4);
					index += 4;

					tlvList.Add(new TlvData
					{
						Tag = tag,
						TagName = GetTagName(tag),
						Length = 2,
						Value = val,
						Dgi = dgi,
						Section = section,
						Depth = depth
					});
					continue;
				}

				// ── Read Length ──────────────────────────────────────────
				int length = ReadLength(data, ref index, dgi, tag);
				int valueCharCount = length * 2;

				if (index + valueCharCount > data.Length)
					throw new ArgumentException(
						$"Value length {length} exceeds available data " +
						$"for tag {tag}, DGI {dgi}. " +
						$"Index={index}, DataLength={data.Length}");

				// ── Read Value ───────────────────────────────────────────
				int valuePos = index;
				string value = data.Substring(index, valueCharCount);
				index += valueCharCount;

				// ── Enrich Value ─────────────────────────────────────────
				string enrichedValue = EnrichValue(tag, value);

				// ── Build node ───────────────────────────────────────────
				var tlv = new TlvData
				{
					Tag = tag,
					TagName = GetTagName(tag),
					Length = length,
					Value = enrichedValue,
					Dgi = dgi,
					Section = section,
					Depth = depth
				};

				// ── Recurse into constructed tags ─────────────────────────
				if (IsConstructedTag(tag) && valueCharCount > 0)
				{
					string rawValue = data.Substring(valuePos, valueCharCount);
					var children = ParseTlv(rawValue, dgi, section, depth + 1);
					tlv.Children.AddRange(children);
				}

				tlvList.Add(tlv);
			}

			return tlvList;
		}

		// ── PRIVATE: READ BER-TLV LENGTH ─────────────────────────────────
		private int ReadLength(string data, ref int index, string dgi, string tag)
		{
			if (index + 2 > data.Length)
				throw new ArgumentException(
					$"Incomplete length for tag {tag}, DGI {dgi}");

			string lenHex = data.Substring(index, 2);

			if (!IsValidHex(lenHex))
				throw new ArgumentException(
					$"Non-hex length '{lenHex}' for tag {tag}, DGI {dgi}. " +
					"Check for stray separators in input.");

			int len = Convert.ToInt32(lenHex, 16);
			index += 2;

			if (len == 0x81)
			{
				if (index + 2 > data.Length)
					throw new ArgumentException(
						$"Incomplete 0x81 extended length for tag {tag}, DGI {dgi}");
				lenHex = data.Substring(index, 2);
				if (!IsValidHex(lenHex))
					throw new ArgumentException(
						$"Non-hex 0x81 extended length '{lenHex}', tag {tag}, DGI {dgi}");
				len = Convert.ToInt32(lenHex, 16);
				index += 2;
			}
			else if (len == 0x82)
			{
				if (index + 4 > data.Length)
					throw new ArgumentException(
						$"Incomplete 0x82 extended length for tag {tag}, DGI {dgi}");
				lenHex = data.Substring(index, 4);
				if (!IsValidHex(lenHex))
					throw new ArgumentException(
						$"Non-hex 0x82 extended length '{lenHex}', tag {tag}, DGI {dgi}");
				len = Convert.ToInt32(lenHex, 16);
				index += 4;
			}

			return len;
		}

		// ── PRIVATE: ENRICH VALUE ─────────────────────────────────────────
		private string EnrichValue(string tag, string value)
		{
			string tagUp = tag.Trim().ToUpper();

			if (_asciiTags.Contains(tagUp))
				return $"{value}  -->  {HexToAscii(value)}";

			if (_dateTags.Contains(tagUp))
			{
				// EMV 5F24/5F25 are n6 BCD: exactly 6 decimal digits (YYMMDD).
				if (value.Length != 6 || !value.All(char.IsDigit))
					return $"{value}  -->  [Invalid Date]";

				string dd = value.Substring(4, 2);
				string mm = value.Substring(2, 2);
				string yy = value.Substring(0, 2);

				string cmp = CompareDate(value);
				string state = cmp == "Invalid"
					? "Invalid Date"
					: tagUp == "5F24"
						? (cmp == "Past" ? "Card Expired" : "Card Valid")
						: (cmp == "Future" ? "Card Not Active" : "Card Active");

				return $"{value}  -->  {dd}/{mm}/{yy} (DD/MM/YY) [{state}]";
			}

			if (tagUp == "57")
				return EnrichTrack2(value);

			if (tagUp == "8E")
				return EnrichCvmList(value);

			if (tagUp == "82")
				return EnrichAip(value);

			if (tagUp == "9F07")
				return EnrichAuc(value);

			if (_countryTags.Contains(tagUp))
				return EnrichCountry(value);

			if (_currencyTags.Contains(tagUp))
				return EnrichCurrency(value);

			if (tagUp == "5F56")
				return EnrichCountryAlpha3(value);

			if (_panTags.Contains(tagUp))
			{
				string pan = StripFPadding(value);
				string state = LuhnCheck(pan) ? "PAN Verified" : "Invalid PAN";
				string formatted = FormatPan(pan);
				return $"{value}  -->  {formatted} [{state}]";
			}

			return value;
		}

		// ── PRIVATE: TRACK 2 EQUIVALENT DATA (TAG 57) ─────────────────────
		// PAN + 'D' separator + Expiry (YYMM) + Service Code (3) + PVKI (1)
		// + PVV (4) + iCVV (3) + trailing padding.
		private string EnrichTrack2(string value)
		{
			string v = value.Trim().ToUpper();
			int sep = v.IndexOf('D');

			// PAN is 12-19 digits before the 'D' separator.
			if (sep < 12 || sep > 19)
				return $"{value}  -->  [Invalid Track 2 Data]";

			string pan = v.Substring(0, sep);
			string rest = v.Substring(sep + 1);

			if (!pan.All(char.IsDigit)
				|| rest.Length < 7
				|| !rest.Take(7).All(char.IsDigit))
				return $"{value}  -->  [Invalid Track 2 Data]";

			string yy = rest.Substring(0, 2);
			string mm = rest.Substring(2, 2);
			string svc = rest.Substring(4, 3);
			string disc = rest.Substring(7);

			var sb = new StringBuilder();
			sb.Append($"PAN: {FormatPan(pan)}");
			sb.Append($", Expiry: {mm}/{yy} (MM/YY)");
			sb.Append($", Service Code: {svc}");

			if (disc.Length >= 1) sb.Append($", PVKI: {disc.Substring(0, 1)}");
			if (disc.Length >= 5) sb.Append($", PVV: {disc.Substring(1, 4)}");
			if (disc.Length >= 8) sb.Append($", iCVV: {disc.Substring(5, 3)}");
			if (disc.Length > 8) sb.Append($", Padding: {disc.Substring(8)}");

			int month = int.Parse(mm);
			string state = month < 1 || month > 12
				? "Invalid Expiry"
				: LuhnCheck(pan) ? "PAN Verified" : "Invalid PAN";

			return $"{value}  -->  {sb} [{state}]";
		}

		// ── PRIVATE: APPLICATION INTERCHANGE PROFILE (TAG 82) ─────────────
		// 2-byte bitmask of card capabilities, per EMV Book 3 Annex C1.
		private string EnrichAip(string value)
		{
			string v = value.Trim().ToUpper();

			if (v.Length != 4 || !IsValidHex(v))
				return $"{value}  -->  [Invalid AIP]";

			int b1 = Convert.ToInt32(v.Substring(0, 2), 16);
			int b2 = Convert.ToInt32(v.Substring(2, 2), 16);

			var f = new List<string>();
			if ((b1 & 0x40) != 0) f.Add("SDA supported");
			if ((b1 & 0x20) != 0) f.Add("DDA supported");
			if ((b1 & 0x10) != 0) f.Add("Cardholder verification supported");
			if ((b1 & 0x08) != 0) f.Add("Terminal risk management to be performed");
			if ((b1 & 0x04) != 0) f.Add("Issuer authentication supported");
			if ((b1 & 0x02) != 0) f.Add("On-device cardholder verification supported");
			if ((b1 & 0x01) != 0) f.Add("CDA supported");
			if ((b2 & 0x80) != 0) f.Add("Contactless EMV mode supported");
			if ((b1 & 0x80) != 0) f.Add("RFU (byte 1 bit 8)");
			for (int bit = 6; bit >= 0; bit--)
				if ((b2 & (1 << bit)) != 0) f.Add($"RFU (byte 2 bit {bit + 1})");

			return $"{value}  -->  "
				+ (f.Count > 0 ? string.Join(" | ", f) : "No capabilities set");
		}

		// ── PRIVATE: APPLICATION USAGE CONTROL (TAG 9F07) ─────────────────
		// 2-byte bitmask of where the card is allowed to be used.
		private string EnrichAuc(string value)
		{
			string v = value.Trim().ToUpper();

			if (v.Length != 4 || !IsValidHex(v))
				return $"{value}  -->  [Invalid AUC]";

			int b1 = Convert.ToInt32(v.Substring(0, 2), 16);
			int b2 = Convert.ToInt32(v.Substring(2, 2), 16);

			var f = new List<string>();
			if ((b1 & 0x80) != 0) f.Add("Domestic cash");
			if ((b1 & 0x40) != 0) f.Add("International cash");
			if ((b1 & 0x20) != 0) f.Add("Domestic goods");
			if ((b1 & 0x10) != 0) f.Add("International goods");
			if ((b1 & 0x08) != 0) f.Add("Domestic services");
			if ((b1 & 0x04) != 0) f.Add("International services");
			if ((b1 & 0x02) != 0) f.Add("ATMs");
			if ((b1 & 0x01) != 0) f.Add("Terminals other than ATMs");
			if ((b2 & 0x80) != 0) f.Add("Domestic cashback");
			if ((b2 & 0x40) != 0) f.Add("International cashback");
			for (int bit = 5; bit >= 0; bit--)
				if ((b2 & (1 << bit)) != 0) f.Add($"RFU (byte 2 bit {bit + 1})");

			return $"{value}  -->  "
				+ (f.Count > 0 ? "Valid for: " + string.Join(" | ", f) : "No usage allowed");
		}

		// ── PRIVATE: CVM LIST (TAG 8E) ────────────────────────────────────
		// 4-byte Amount X + 4-byte Amount Y + 2-byte CVM Rules
		// (CVM Code + Condition Code), per EMV Book 3.
		private string EnrichCvmList(string value)
		{
			string v = value.Trim().ToUpper();

			if (v.Length < 20 || (v.Length - 16) % 4 != 0 || !IsValidHex(v))
				return $"{value}  -->  [Invalid CVM List]";

			long x = Convert.ToInt64(v.Substring(0, 8), 16);
			long y = Convert.ToInt64(v.Substring(8, 8), 16);

			var rules = new List<string>();
			for (int i = 16; i < v.Length; i += 4)
			{
				int code = Convert.ToInt32(v.Substring(i, 2), 16);
				int cond = Convert.ToInt32(v.Substring(i + 2, 2), 16);
				string onFail = (code & 0x40) != 0 ? "else next" : "else fail";
				rules.Add($"{v.Substring(i, 4)}: {CvmCodeName(code & 0x3F)}"
					+ $" / {CvmConditionName(cond)} ({onFail})");
			}

			return $"{value}  -->  X: {x}, Y: {y} | " + string.Join(" | ", rules);
		}

		private string CvmCodeName(int code)
		{
			switch (code)
			{
				case 0x00: return "Fail CVM processing";
				case 0x01: return "Plaintext PIN by ICC";
				case 0x02: return "Enciphered PIN verified online";
				case 0x03: return "Plaintext PIN by ICC + Signature";
				case 0x04: return "Enciphered PIN by ICC";
				case 0x05: return "Enciphered PIN by ICC + Signature";
				case 0x1E: return "Signature (paper)";
				case 0x1F: return "No CVM required";
				case 0x3F: return "Not available";
			}
			if (code >= 0x20 && code <= 0x2F) return $"Payment system specific ({code:X2})";
			if (code >= 0x30 && code <= 0x3E) return $"Issuer specific ({code:X2})";
			return $"RFU ({code:X2})";
		}

		private string CvmConditionName(int cond)
		{
			switch (cond)
			{
				case 0x00: return "Always";
				case 0x01: return "If unattended cash";
				case 0x02: return "If not unattended cash, manual cash or cashback";
				case 0x03: return "If terminal supports the CVM";
				case 0x04: return "If manual cash";
				case 0x05: return "If purchase with cashback";
				case 0x06: return "If in application currency and under X";
				case 0x07: return "If in application currency and over X";
				case 0x08: return "If in application currency and under Y";
				case 0x09: return "If in application currency and over Y";
			}
			return cond >= 0x80
				? $"Payment system specific ({cond:X2})"
				: $"RFU ({cond:X2})";
		}

		// ── PRIVATE: ISO COUNTRY / CURRENCY ENRICHMENT ────────────────────
		// n3 codes are stored in 2 bytes BCD: 4 hex digits with a leading zero.
		private string EnrichCountry(string value)
		{
			if (value.Length != 4 || value[0] != '0' || !value.All(char.IsDigit))
				return $"{value}  -->  [Invalid Country Code]";

			var iso = IsoCodesDictionary.FindByNumeric(value.Substring(1));
			if (iso == null || string.IsNullOrEmpty(iso.Country))
				return $"{value}  -->  [Invalid Country Code]";

			return $"{value}  -->  {iso.Country} ({iso.Alpha3})";
		}

		private string EnrichCurrency(string value)
		{
			if (value.Length != 4 || value[0] != '0' || !value.All(char.IsDigit))
				return $"{value}  -->  [Invalid Currency Code]";

			var iso = IsoCodesDictionary.FindByNumeric(value.Substring(1));
			if (iso == null || string.IsNullOrEmpty(iso.Currency))
				return $"{value}  -->  [Invalid Currency Code]";

			return string.IsNullOrEmpty(iso.Country)
				? $"{value}  -->  {iso.Currency} - {iso.CurrencyName}"
				: $"{value}  -->  {iso.Currency} - {iso.CurrencyName} ({iso.Country})";
		}

		// 5F56 holds the ISO 3166 alpha-3 code as 3 ASCII characters.
		private string EnrichCountryAlpha3(string value)
		{
			string ascii = HexToAscii(value);
			if (value.Length != 6 || ascii.StartsWith("("))
				return $"{value}  -->  [Invalid Country Code]";

			var iso = IsoCodesDictionary.FindByAlpha3(ascii);
			if (iso == null || string.IsNullOrEmpty(iso.Country))
				return $"{value}  -->  {ascii} [Invalid Country Code]";

			return $"{value}  -->  {ascii} - {iso.Country}";
		}

		// ── PRIVATE: STRIP TRAILING 'F' PADDING (BCD PAN) ─────────────────
		private string StripFPadding(string hex)
		{
			if (string.IsNullOrEmpty(hex)) return hex;
			return hex.TrimEnd('F', 'f');
		}

		// ── PRIVATE: FORMAT PAN INTO 4-DIGIT GROUPS ───────────────────────
		private string FormatPan(string digits)
		{
			if (string.IsNullOrEmpty(digits)) return digits;
			var sb = new StringBuilder();
			for (int i = 0; i < digits.Length; i++)
			{
				if (i > 0 && i % 4 == 0) sb.Append(' ');
				sb.Append(digits[i]);
			}
			return sb.ToString();
		}

		// ── PRIVATE: VALIDATION STATE CHECK ───────────────────────────────
		private bool IsValidationFailure(string status)
		{
			if (string.IsNullOrEmpty(status)) return false;
			return status.IndexOf("Invalid", StringComparison.OrdinalIgnoreCase) >= 0
				|| status.IndexOf("Expired", StringComparison.OrdinalIgnoreCase) >= 0
				|| status.IndexOf("Not Active", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		// ── PUBLIC: LUHN CHECK ────────────────────────────────────────────
		public bool LuhnCheck(string digits)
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

		// ── PRIVATE: IS CONSTRUCTED TAG ───────────────────────────────────
		private bool IsConstructedTag(string tag)
		{
			if (string.IsNullOrEmpty(tag) || tag.Length < 2) return false;
			try { return (Convert.ToInt32(tag.Substring(0, 2), 16) & 0x20) == 0x20; }
			catch { return false; }
		}

		// ── PRIVATE: HEX VALIDATION ───────────────────────────────────────
		private bool IsValidHex(string input, params char[] allowedExtras)
		{
			if (string.IsNullOrEmpty(input)) return true;
			foreach (char c in input)
			{
				bool isHex = (c >= '0' && c <= '9')
							|| (c >= 'A' && c <= 'F')
							|| (c >= 'a' && c <= 'f');
				bool isExtra = allowedExtras.Contains(c);
				if (!isHex && !isExtra) return false;
			}
			return true;
		}

		// ── PUBLIC: FORMAT OUTPUT (plain text) ────────────────────────────
		public string FormatOutput(List<TlvData> rootItems)
		{
			var sb = new StringBuilder();
			string lastSection = null;

			void WriteNode(TlvData tlv)
			{
				if (tlv.Section != lastSection)
				{
					if (lastSection != null) sb.AppendLine();
					sb.AppendLine(tlv.Section);
					lastSection = tlv.Section;
				}

				string indent = new string(' ', tlv.Depth * 2);
				string tag = tlv.Tag.PadLeft(4);
				string len = tlv.Length.ToString("X2");

				sb.AppendLine(
					$"{indent}DGI: {tlv.Dgi}, " +
					$"Tag: {tag}, " +
					$"Tag Name: {tlv.TagName}, " +
					$"Length: {len}, " +
					$"Value: {tlv.Value}");

				foreach (var child in tlv.Children)
					WriteNode(child);
			}

			foreach (var item in rootItems)
				WriteNode(item);

			return sb.ToString();
		}

		// ── PUBLIC: FORMAT OUTPUT (colored RichTextBox) ───────────────────
		public void FormatOutputColored(RichTextBox rtb, List<TlvData> rootItems)
		{
			rtb.Clear();
			rtb.SuspendLayout();

			// Colour palette
			Color colSection = Color.FromArgb(58, 120, 210);   // blue    — section header
			Color colDgi = Color.FromArgb(255, 148, 0, 211);  // grey    — labels
			Color colTag = Color.FromArgb(180, 80, 0);     // amber   — tag hex
			Color colTagName = Color.FromArgb(255, 0, 100, 0);    // green   — tag name
			Color colLength = Color.FromArgb(100, 80, 180);   // purple  — length
			Color colValue = Color.FromArgb(255, 255, 69, 0);     // dark    — hex value
			Color colDecoded = Color.FromArgb(160, 30, 30);    // red     — --> decoded
			Color colDefault = Color.FromArgb(30, 35, 45);
			Color columnDgi = Color.FromArgb(211, 84, 0);     // deep orange — hex value
			Color colSuccess = Color.FromArgb(0, 130, 0);     // green   — passed validation
			Color colFailure = Color.FromArgb(200, 0, 0);     // red     — failed validation
			//Color colSection = Color.FromArgb(70, 130, 180);   // steel blue
			//Color colDgi = Color.FromArgb(149, 165, 166);  // soft grey
			//Color colTag = Color.FromArgb(243, 156, 18);   // amber
			//Color colTagName = Color.FromArgb(46, 204, 113);   // emerald green
			//Color colLength = Color.FromArgb(155, 89, 182);   // amethyst
			//Color colValue = Color.FromArgb(230, 126, 34);   // carrot orange
			//Color colDecoded = Color.FromArgb(231, 76, 60);    // alizarin red
			//Color colDefault = Color.FromArgb(33, 37, 43);     // dark background

			string lastSection = null;

			void Append(string text, Color color, bool bold = false)
			{
				rtb.SelectionStart = rtb.TextLength;
				rtb.SelectionLength = 0;
				rtb.SelectionColor = color;
				rtb.SelectionFont = new Font(rtb.Font,
					bold ? FontStyle.Bold : FontStyle.Regular);
				rtb.AppendText(text);
				rtb.SelectionColor = colDefault;
			}

			void WriteNode(TlvData tlv)
			{
				// Section header
				if (tlv.Section != lastSection)
				{
					if (lastSection != null)
						Append(Environment.NewLine, colDefault);
					Append(tlv.Section + Environment.NewLine, colSection, bold: true);
					lastSection = tlv.Section;
				}

				string indent = new string(' ', tlv.Depth * 2);
				string len = tlv.Length.ToString("X2");

				Append(indent, colDefault, bold: true);
				Append("DGI: ", colDgi, bold: true);
				Append(tlv.Dgi, columnDgi, bold: true);
				Append(", Tag: ", colDgi, bold: true);
				Append(tlv.Tag.PadLeft(4), colTag, bold: true);
				Append(", Tag Name: ", colDgi, bold: true);
				Append(tlv.TagName, colTagName, bold: true);
				Append(", Length: ", colDgi, bold: true);
				Append(len, colLength, bold: true);
				Append(", Value: ", colDgi, bold: true);

				// Split value on "-->" to colour decoded part separately
				if (tlv.Value.Contains("-->"))
				{
					int arrowIdx = tlv.Value.IndexOf("-->");
					string hexPart = tlv.Value.Substring(0, arrowIdx);
					string decoded = tlv.Value.Substring(arrowIdx);
					Append(hexPart, colValue, bold: true);

					// If decoded ends with a [state] tag, colour that tag
					// green for success and red for failure.
					int bStart = decoded.LastIndexOf('[');
					int bEnd = decoded.LastIndexOf(']');
					if (bStart >= 0 && bEnd > bStart)
					{
						string before = decoded.Substring(0, bStart);
						string status = decoded.Substring(bStart, bEnd - bStart + 1);
						string after = decoded.Substring(bEnd + 1);

						if (before.Length > 0)
							Append(before, colDecoded, bold: true);

						Color statusColor = IsValidationFailure(status)
							? colFailure : colSuccess;
						Append(status, statusColor, bold: true);

						if (after.Length > 0)
							Append(after, colDecoded, bold: true);
					}
					else
					{
						Append(decoded, colDecoded, bold: true);
					}
				}
				else
				{
					Append(tlv.Value, colValue, bold: true);
				}

				Append(Environment.NewLine, colDefault);

				foreach (var child in tlv.Children)
					WriteNode(child);
			}

			foreach (var item in rootItems)
				WriteNode(item);

			rtb.SelectionStart = 0;
			rtb.ResumeLayout();
		}

		// ── PUBLIC: DATE COMPARE ──────────────────────────────────────────
		public string CompareDate(string yymmdd)
		{
			try
			{
				int yy = int.Parse(yymmdd.Substring(0, 2));
				// EMV Book 4 year window: YY 00-49 => 20YY, 50-99 => 19YY.
				int year = yy <= 49 ? 2000 + yy : 1900 + yy;

				var d = new DateTime(
					year,
					int.Parse(yymmdd.Substring(2, 2)),
					int.Parse(yymmdd.Substring(4, 2)));

				if (d.Date == DateTime.Today) return "Today";
				return d.Date > DateTime.Today ? "Future" : "Past";
			}
			catch { return "Invalid"; }
		}

		// ── PUBLIC: HEX → ASCII ───────────────────────────────────────────
		public string HexToAscii(string hex)
		{
			if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0)
				return "(invalid)";
			try
			{
				byte[] bytes = Enumerable.Range(0, hex.Length / 2)
					.Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16))
					.ToArray();
				return Encoding.ASCII.GetString(bytes);
			}
			catch { return "(decode error)"; }
		}

		// ── PUBLIC: TAG NAME LOOKUP ───────────────────────────────────────
		public string GetTagName(string tag)
		{
			if (string.IsNullOrEmpty(tag)) return "Invalid Tag";
			return _tagNames.TryGetValue(tag.Trim().ToUpper(), out string name)
				? name
				: tag.Trim().ToUpper();
		}

		// ── TAG DICTIONARY ────────────────────────────────────────────────
		private static readonly Dictionary<string, string> _tagNames =
			new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			{ "4F",   "Application Identifier (AID)" },
			{ "50",   "Application Label" },
			{ "57",   "Track 2 Equivalent Data" },
			{ "5A",   "Application PAN" },
			{ "5F20", "Cardholder Name" },
			{ "5F24", "Application Expiration Date" },
			{ "5F25", "Application Effective Date" },
			{ "5F28", "Issuer Country Code" },
			{ "5F2A", "Transaction Currency Code" },
			{ "5F2D", "Language Preference" },
			{ "5F30", "Service Code" },
			{ "5F34", "Application PAN Sequence Number" },
			{ "5F56", "Issuer Country Code (alpha3)" },
			{ "61",   "Application Template" },
			{ "6F",   "FCI Template" },
			{ "70",   "Template (70)" },
			{ "82",   "Application Interchange Profile (AIP)" },
			{ "84",   "Dedicated File (DF) Name" },
			{ "87",   "Application Priority Indicator" },
			{ "88",   "Short File Identifier (SFI)" },
			{ "8A",   "Authorization Response Code" },
			{ "8C",   "CDOL1" },
			{ "8D",   "CDOL2" },
			{ "8E",   "CVM List" },
			{ "8F",   "CA Public Key Index" },
			{ "90",   "Issuer Public Key Certificate" },
			{ "92",   "Issuer Public Key Remainder" },
			{ "94",   "Application File Locator" },
			{ "95",   "Terminal Verification Results (TVR)" },
			{ "9A",   "Transaction Date" },
			{ "9C",   "Transaction Type" },
			{ "9F02", "Amount Authorized" },
			{ "9F03", "Amount Other" },
			{ "9F07", "Application Usage Control" },
			{ "9F08", "Application Version Number" },
			{ "9F0D", "Issuer Action Code - Default" },
			{ "9F0E", "Issuer Action Code - Denial" },
			{ "9F0F", "Issuer Action Code - Online" },
			{ "9F10", "Issuer Application Data" },
			{ "9F11", "Issuer Code Table Index" },
			{ "9F12", "Application Preferred Name" },
			{ "9F14", "Counter 1 Lower Limit" },
			{ "9F17", "PIN Try Counter" },
			{ "9F1A", "Terminal Country Code" },
			{ "9F23", "Counter 1 Upper Limit" },
			{ "9F26", "Application Cryptogram" },
			{ "9F27", "Cryptogram Information Data" },
			{ "9F32", "Issuer Public Key Exponent" },
			{ "9F34", "CVM Results" },
			{ "9F36", "Application Transaction Counter (ATC)" },
			{ "9F38", "PDOL" },
			{ "9F42", "Application Currency Code" },
			{ "9F46", "ICC Public Key Certificate" },
			{ "9F47", "ICC Public Key Exponent" },
			{ "9F49", "DDOL" },
			{ "9F4A", "Static Data Authentication Tag List" },
			{ "9F4B", "Signed Dynamic Application Data" },
			{ "9F4D", "Application Program Identifier" },
			{ "9F4F", "Log Format" },
			{ "9F51", "Application Currency Code 2" },
			{ "9F52", "Application Default Action (ADA)" },
			{ "9F56", "Issuer Authentication Indicator" },
			{ "9F5A", "Application Program Identifier (Program ID)" },
			{ "9F66", "Terminal Transaction Qualifiers (TTQ)" },
			{ "9F69", "Card Authentication Related Data" },
			{ "9F6C", "Card Transaction Qualifiers" },
			{ "9F6E", "FCI Issuer Discretionary Data" },
			{ "9F70", "Protected Data Envelope 1" },
			{ "9F71", "Protected Data Envelope 2" },
			{ "9F72", "Protected Data Envelope 3" },
			{ "9F73", "Protected Data Envelope 4" },
			{ "9F74", "Protected Data Envelope 5" },
			{ "9F75", "Unprotected Data Envelope 1" },
			{ "9F76", "Unprotected Data Envelope 2" },
			{ "9F77", "Unprotected Data Envelope 3" },
			{ "9F78", "Unprotected Data Envelope 4" },
			{ "9F79", "Unprotected Data Envelope 5" },
			{ "9F7E", "Application Life Cycle Data" },
			{ "A5",   "FCI Proprietary Template" },
			{ "BF0C", "FCI Issuer Discretionary Data" },
			{ "C3",   "Card Issuer Action Code - Decline" },
			{ "C4",   "Card Issuer Action Code - Offline" },
			{ "C5",   "Card Issuer Action Code - Online" },
			{ "C7",   "CDOL1 Related Data Length" },
			{ "C8",   "CRM Country Code" },
			{ "C9",   "CRM Currency Code" },
			{ "CA",   "Accumulator 1 Lower Limit" },
			{ "CB",   "Accumulator 1 Upper Limit" },
			{ "CD",   "Card Issuer Action Code (PayPass) - Default" },
			{ "CE",   "Card Issuer Action Code (PayPass) - Online" },
			{ "CF",   "Card Issuer Action Code (PayPass) - Decline" },
			{ "D1",   "Accumulator 1 Currency Conversion Table" },
			{ "D2",   "Common Currency Conversion Table" },
			{ "D3",   "Additional Check Table" },
			{ "D5",   "Application Control" },
			{ "D6",   "Default ARPC Response Code" },
			{ "D7",   "Application Control (PayPass)" },
			{ "D8",   "AIP (PayPass)" },
			{ "D9",   "AFL (PayPass)" },
			{ "DE",   "Log Data Table" },
			{ "DF11", "Accumulator 1 Control (Contact)" },
			{ "DF12", "Accumulator 1 Control (Contactless)" },
			{ "DF14", "Accumulator 2 Control (Contact)" },
			{ "DF15", "Accumulator 2 Control (Contactless)" },
			{ "DF16", "Accumulator 2 Currency Code" },
			{ "DF17", "Accumulator 2 Currency Conversion Table" },
			{ "DF18", "Accumulator 2 Lower Limit" },
			{ "DF19", "Accumulator 2 Upper Limit" },
			{ "DF1A", "Counter 1 Control (Contact)" },
			{ "DF1B", "Counter 1 Control (Contactless)" },
			{ "DF1D", "Counter 2 Control (Contact)" },
			{ "DF1E", "Counter 2 Control (Contactless)" },
			{ "DF1F", "Counter 2 Lower Limit" },
			{ "DF21", "Counter 2 Upper Limit" },
			{ "DF22", "MTA CVM (Contact)" },
			{ "DF23", "MTA CVM (Contactless)" },
			{ "DF24", "MTA Currency Code" },
			{ "DF25", "MTA NoCVM (Contact)" },
			{ "DF26", "MTA NoCVM (Contactless)" },
			{ "DF27", "Number of Days Offline Limit" },
			{ "DF28", "Accumulator 1 CVR Dependency (Contact)" },
			{ "DF29", "Accumulator 1 CVR Dependency (Contactless)" },
			{ "DF2A", "Accumulator 2 CVR Dependency (Contact)" },
			{ "DF2B", "Accumulator 2 CVR Dependency (Contactless)" },
			{ "DF2C", "Counter 1 CVR Dependency (Contact)" },
			{ "DF2D", "Counter 1 CVR Dependency (Contactless)" },
			{ "DF2E", "Counter 2 CVR Dependency (Contact)" },
			{ "DF2F", "Counter 2 CVR Dependency (Contactless)" },
			{ "DF30", "Interface Enabling Switch" },
			{ "DF34", "AC Session Key Counter Limit (Contactless)" },
			{ "DF36", "PIN Decipherments Error Counter Limit" },
			{ "DF3C", "CVR Issuer Discretionary Data (Contact)" },
			{ "DF3D", "CVR Issuer Discretionary Data (Contactless)" },
			{ "DF3E", "Interface Identifier" },
			{ "DF3F", "Read Record Filter (Contact)" },
			{ "DF40", "Read Record Filter (Contactless)" },
			{ "DF41", "DS Management Control" },
			{ "DF44", "Key Derivation Index (Contactless)" },
			{ "DF45", "PIN Try Limit" },
			{ "8000", "IMK-KEYSET" },
			{ "8001", "IMK-KEY CL" },
			{ "8010", "Reference PIN" },
			{ "8201", "CRT-8201" },
			{ "8202", "CRT-8202" },
			{ "8203", "CRT-8203" },
			{ "8204", "CRT-8204" },
			{ "8205", "CRT-8205" },
			{ "9010", "PIN Related Data" },
			{ "A002", "Common Risk Management Parameters" },
			{ "A005", "GPO Response" },
			{ "A006", "ICC IDN (Contact)" },
			{ "A007", "Application Status and ATC Limit" },
			{ "A008", "PIN Decipherments Error Counter Limit" },
			{ "A009", "Application Life Cycle Data" },
			{ "A00A", "Transaction Parameters" },
			{ "A00B", "Transaction Parameters B" },
			{ "A00E", "Transaction Parameters E" },
			{ "A00F", "Common Currency Conversion Table" },
			{ "A012", "Risk Management Parameters (Contact)" },
			{ "A013", "Application Control (Contact)" },
			{ "A014", "Read Record Filter (Contact)" },
			{ "A015", "Card Issuer Action Codes (Contact)" },
			{ "A016", "ICC IDN (Contactless)" },
			{ "A017", "3DES Key Information (Contact)" },
			{ "A022", "Risk Management Parameters (Contactless)" },
			{ "A023", "Application Control (Contactless)" },
			{ "A024", "Read Record Filter (Contactless)" },
			{ "A025", "Card Issuer Action Codes (Contactless)" },
			{ "A027", "3DES Key Information (Contactless)" },
			{ "B002", "Log Configuration" },
			{ "B005", "GPO Response" },
			{ "B011", "B011" },
			{ "B012", "B012" },
			{ "B013", "B013" },
			{ "B014", "B014" },
			{ "B015", "B015" },
			{ "B016", "B016" },
			{ "B017", "B017" },
			{ "B018", "B018" },
			{ "B019", "B019" },
			{ "B01A", "B01A" },
			{ "9F57", "Issuer Country Code 2" },
			{ "9F63", "Offline Counter Initial Value" },
			{ "9F68", "Card Additional Processes" },
			{ "DF31", "Contactless Transaction Counter Upper Limit (CLTCUL)" },
			{ "DF71", "VLP Funds Limit" },
		};
	}
}