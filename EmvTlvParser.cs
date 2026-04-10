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

		// ── CONSTANTS ────────────────────────────────────────────────────
		public readonly string[] SpecialDGIs =
		{
			"8000","8001","8201","8202","8203","8204","8205",
			"A001","A002","A005","A006","A007","A008","A009",
			"A00A","A00B","A00E","A00F","A012","A013","A014",
			"A015","A016","A017","A022","A023","A024","A025",
			"A027","B002","B005","B011","B012","B013","B014",
			"B015","B016","B017","B018","B019","B01A","8010","9010"
		};

		private readonly string[] _asciiTags = { "5F20", "50", "5F2D", "9F12" };
		private readonly string[] _dateTags = { "5F24", "5F25" };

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
		//public List<TlvData> ParseEmvData(string emvData)
		//{
		//	var result = new List<TlvData>();
		//	if (string.IsNullOrWhiteSpace(emvData))
		//		return result;

		//	var sectionBlocks = SplitIntoSections(emvData);

		//	foreach (var (sectionName, sectionData) in sectionBlocks)
		//	{
		//		string cleaned = sectionData.Trim();
		//		if (string.IsNullOrEmpty(cleaned)) continue;

		//		if (!IsValidHex(cleaned, '~', '-'))
		//			throw new ArgumentException(
		//				$"Section {sectionName} contains invalid characters. " +
		//				"Only hex and separators (~, -) are allowed.");

		//		string[] segments = cleaned.Split(
		//			new[] { '~' }, StringSplitOptions.RemoveEmptyEntries);

		//		foreach (var segment in segments)
		//		{
		//			ExtractDgiAndData(segment, out string dgi, out string tlvData);

		//			if (string.IsNullOrEmpty(tlvData)) continue;

		//			if (!IsValidHex(dgi))
		//				throw new ArgumentException($"Invalid DGI: '{dgi}'");

		//			tlvData = StripLengthHeader(tlvData, dgi);
		//			tlvData = tlvData.Replace("-", "");

		//			if (string.IsNullOrEmpty(tlvData)) continue;

		//			var items = ParseTlv(tlvData, dgi, sectionName, depth: 0);
		//			result.AddRange(items);
		//		}
		//	}

		//	return result;
		//}

		// ── PRIVATE: SPLIT INPUT INTO NAMED SECTIONS ──────────────────────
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
		//private List<(string Name, string Data)> SplitIntoSections(string raw)
		//{
		//	var sections = new List<(string, string)>();
		//	var markers = new[] { "XEMV", "XPSE", "PPSE" };

		//	var found = new List<(int Index, string Name)>();
		//	foreach (var m in markers)
		//	{
		//		int pos = raw.IndexOf(m, StringComparison.OrdinalIgnoreCase);
		//		if (pos >= 0)
		//			found.Add((pos, m));
		//	}

		//	found = found.OrderBy(f => f.Index).ToList();

		//	if (found.Count == 0)
		//	{
		//		sections.Add(("DATA", raw));
		//		return sections;
		//	}

		//	for (int i = 0; i < found.Count; i++)
		//	{
		//		int start = found[i].Index + found[i].Name.Length;
		//		int end = (i + 1 < found.Count) ? found[i + 1].Index : raw.Length;
		//		string blockData = raw.Substring(start, end - start).Trim();
		//		sections.Add((found[i].Name, blockData));
		//	}

		//	return sections;
		//}

		// ── PRIVATE: EXTRACT DGI + DATA ───────────────────────────────────
		private void ExtractDgiAndData(string segment,
										out string dgi, out string tlvData)
		{
			int dashIdx = segment.IndexOf('-');
			if (dashIdx > 0)
			{
				dgi = segment.Substring(0, dashIdx);
				tlvData = segment.Substring(dashIdx + 1).Replace("-", "");
				return;
			}

			if (segment.Length < 4)
				throw new ArgumentException(
					$"Segment too short to extract DGI: '{segment}'");

			dgi = segment.Substring(0, 4);
			tlvData = segment.Length > 4
				? segment.Substring(4).Replace("-", "")
				: string.Empty;
		}

		// ── PRIVATE: STRIP BER LENGTH HEADER ─────────────────────────────
		private string StripLengthHeader(string tlvData, string dgi)
		{
			if (Array.Exists(SpecialDGIs, s => s == dgi))
				return tlvData;

			if (tlvData.StartsWith("81") && tlvData.Length >= 4)
				return tlvData.Substring(4);

			if (tlvData.StartsWith("8200") && tlvData.Length >= 6)
				return tlvData.Substring(6);

			if (tlvData.Length >= 2)
				return tlvData.Substring(2);

			return tlvData;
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
				if (value.Length < 6) return value;

				string dd = value.Substring(4, 2);
				string mm = value.Substring(2, 2);
				string yy = value.Substring(0, 2);
				string state = tagUp == "5F24"
					? (CompareDate(value) == "Past" ? "Card Expired" : "Card Valid")
					: (CompareDate(value) == "Future" ? "Card Not Active" : "Card Active");

				return $"{value}  -->  {dd}/{mm}/{yy} (DD/MM/YY) [{state}]";
			}

			return value;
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
				Append(tlv.Dgi, colDgi, bold: true);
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
					Append(decoded, colDecoded, bold: true);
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
				var d = new DateTime(
					2000 + int.Parse(yymmdd.Substring(0, 2)),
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
		};
	}
}