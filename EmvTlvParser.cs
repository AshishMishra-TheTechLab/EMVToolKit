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
			// Undecoded hex as read from the input. Value is re-derived from
			// this once the scheme is known, so decoding is scheme-aware.
			public string RawValue { get; set; }
			public string Dgi { get; set; }
			// Length of the enclosing DGI record (bytes) and a running record
			// number. Set on root nodes only; the formatters use them to print
			// one "DGI: xxxx, Length: yy" header per record.
			public int DgiLength { get; set; } = -1;
			public int RecordIndex { get; set; } = -1;
			public string Section { get; set; }
			public int Depth { get; set; }
			public bool NotTlv { get; set; }           // a DGI whose content is not a tag list: kept as one raw block
			public List<TlvData> Children { get; set; } = new List<TlvData>();
		}

		// ── CONSTANTS (loaded from EmvTagConfig.json — see EmvTagConfig) ──
		public readonly string[] SpecialDGIs = EmvTagConfig.Current.SpecialDGIs;

		// ── SCHEME-AWARE NAMING ──────────────────────────────────────────
		// Tag names and value decoding come from TagCatalog (JSON files in
		// <exe>\TagCatalog). The scheme is auto-detected from tag 4F / 84
		// unless ForcedSchemeName is set.
		// Follows TagCatalog.Current (so schemes saved on the Schemes screen apply at once) unless set.
		public TagCatalog Catalog { get => _catalog ?? TagCatalog.Current; set => _catalog = value; }
		private TagCatalog? _catalog;

		// null = auto-detect; otherwise a scheme name from schemes.json.
		public string ForcedSchemeName { get; set; }

		// Scheme used for the most recent ParseEmvData call (null = none).
		public SchemeCatalog Scheme { get; private set; }

		// Human-readable outcome of scheme selection for the status bar.
		public string SchemeStatus { get; private set; } = "";

		// ── PUBLIC: PARSE EMV DATA ────────────────────────────────────────
		// DGIs whose content did not parse as TLV in the last parse, with the reason.
		public List<string> RawDgis { get; } = new List<string>();

		public List<TlvData> ParseEmvData(string emvData)
		{
			RawDgis.Clear();
			var result = ParseRaw(emvData);
			SelectScheme(result);
			ApplyScheme(result);
			MarkSameAfls(result);
			MarkSameIccCerts(result);
			return result;
		}

		// Two AFLs (94, or a scheme's contactless AFL such as Maal D8 or
		// Mastercard D9) in different DGIs or tags with the same value: the
		// contact and contactless interfaces would read the same records,
		// which is a personalisation issue. Both rows are marked.
		private void MarkSameAfls(List<TlvData> items)
		{
			var afls = new List<TlvData>();
			void Collect(IEnumerable<TlvData> list)
			{
				foreach (var t in list)
				{
					if (!t.NotTlv && (t.Tag == "94" || ResolveKind(t.Tag) == TagKind.Afl) && !string.IsNullOrEmpty(t.RawValue)) afls.Add(t);
					if (t.Children.Count > 0) Collect(t.Children);
				}
			}
			Collect(items);
			foreach (var group in afls.GroupBy(a => a.RawValue.ToUpperInvariant()).Where(g => g.Select(a => a.Tag + "/" + a.Dgi).Distinct().Count() > 1))
				foreach (var a in group)
				{
					var others = group.Where(o => !ReferenceEquals(o, a)).Select(o => $"tag {o.Tag} in DGI {o.Dgi}").Distinct();
					a.Value = (a.Value.Contains("-->") ? a.Value : a.Value + "  -->") + $" [Issue: same AFL as {string.Join(", ", others)}; contact and contactless should differ]";
				}
		}

		// The same ICC Public Key Certificate (9F46) personalised for contact
		// and contactless: each interface signs its own static data (its own
		// AFL records and AIP), so one certificate cannot verify on both and
		// offline data authentication fails on one interface. Both rows are marked.
		private void MarkSameIccCerts(List<TlvData> items)
		{
			var certs = new List<TlvData>();
			void Collect(IEnumerable<TlvData> list)
			{
				foreach (var t in list)
				{
					if (!t.NotTlv && t.Tag == "9F46" && !string.IsNullOrEmpty(t.RawValue)) certs.Add(t);
					if (t.Children.Count > 0) Collect(t.Children);
				}
			}
			Collect(items);
			var dupes = certs.GroupBy(c => c.RawValue.ToUpperInvariant()).Where(g => g.Select(c => c.Dgi).Distinct().Count() > 1).ToList();
			if (dupes.Count == 0) return;
			CardImage? img = null;
			try { img = CardImage.Build(items, Scheme); } catch { }
			string Iface(TlvData c) => img?.InterfaceOf(new TagOccurrence { Tag = "9F46", Value = c.RawValue, Dgi = (c.Dgi ?? "").ToUpperInvariant() }) ?? "interface unknown";
			foreach (var group in dupes)
			{
				var ifaces = group.Select(Iface).ToList();
				bool both = ifaces.Contains("contact") && ifaces.Contains("contactless");
				foreach (var c in group)
				{
					var others = group.Where(o => !ReferenceEquals(o, c)).Select(o => $"DGI {o.Dgi} ({Iface(o)})").Distinct();
					string why = both || ifaces.Any(i => i == "interface unknown")
						? "contact and contactless need their own certificate, each signing its own static data (AFL records + AIP)"
						: "the same certificate is personalised twice";
					c.Value = (c.Value.Contains("-->") ? c.Value : c.Value + "  -->") + $" [Issue: same ICC certificate as {string.Join(", ", others)}; {why}]";
				}
			}
		}

		// ── SCHEME SELECTION ─────────────────────────────────────────────
		private void SelectScheme(List<TlvData> items)
		{
			if (!string.IsNullOrWhiteSpace(ForcedSchemeName))
			{
				Scheme = Catalog.FindByName(ForcedSchemeName);
				SchemeStatus = Scheme != null
					? $"Scheme: {Scheme.Name} (manual)"
					: $"Scheme: '{ForcedSchemeName}' not in schemes.json";
				return;
			}

			var hits = new List<(SchemeCatalog Scheme, string Tag)>();
			CollectAidHits(items, hits);

			if (hits.Count == 0)
			{
				var (guess, from) = SchemeWithoutAid(items);
				Scheme = guess!;
				SchemeStatus = guess != null
					? $"Scheme: {guess.Name} (auto from {from}; no 4F / 84 in data)"
					: "Scheme: not detected (no 4F / 84 in data)";
				return;
			}

			var distinct = hits.Select(h => h.Scheme).Distinct().ToList();
			Scheme = hits[0].Scheme;
			SchemeStatus = distinct.Count == 1
				? $"Scheme: {Scheme.Name} (auto from {hits[0].Tag})"
				: $"Scheme: {Scheme.Name} (auto from {hits[0].Tag}; also saw "
				  + string.Join(", ", distinct.Skip(1).Select(s => s.Name)) + ")";
		}

		// No AID in the data: the Application Code Level (9F7D, Visa VSDC
		// applets name themselves there) and then the PAN's BIN range.
		private (SchemeCatalog? Scheme, string From) SchemeWithoutAid(List<TlvData> items)
		{
			string? acl = FindRaw(items, "9F7D");
			if (acl != null && HexUtil.IsHex(acl) && acl.Length % 2 == 0)
			{
				string text = new string(Convert.FromHexString(acl).Select(b => b is >= 0x20 and < 0x7F ? (char)b : ' ').ToArray()).ToUpperInvariant();
				if ((text.Contains("VSDC") || text.Contains("VIS ")) && Catalog.FindByName("Visa") is { } v) return (v, "9F7D Application Code Level");
			}
			string? pan = FindRaw(items, "5A")?.TrimEnd('F', 'f');
			if (pan == null && FindRaw(items, "57") is { } t2) { int d = t2.ToUpperInvariant().IndexOf('D'); if (d > 0) pan = t2.Substring(0, d); }
			if (pan == null || pan.Length < 6 || !pan.All(char.IsDigit)) return (null, "");
			string name = BinScheme(pan);
			return name.Length > 0 && Catalog.FindByName(name) is { } s ? (s, $"PAN BIN {pan.Substring(0, 6)}") : (null, "");
		}

		public static string BinScheme(string pan)
		{
			int p2 = int.Parse(pan.Substring(0, 2)), p3 = int.Parse(pan.Substring(0, 3)), p4 = int.Parse(pan.Substring(0, 4));
			if (pan[0] == '4') return "Visa";
			if (p2 is >= 51 and <= 55 || p4 is >= 2221 and <= 2720) return "MasterCard";
			if (p2 is 34 or 37) return "Amex";
			if (p2 == 62) return "UnionPay";
			if (p4 == 6011 || p2 == 65 || p3 is >= 644 and <= 649) return "Discover";
			if (p4 is >= 3528 and <= 3589) return "JCB";
			return "";
		}

		private static string? FindRaw(List<TlvData> items, string tag)
		{
			foreach (var t in items)
			{
				if (t.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(t.RawValue)) return t.RawValue;
				if (t.Children.Count > 0 && FindRaw(t.Children, tag) is { } r) return r;
			}
			return null;
		}

		private void CollectAidHits(List<TlvData> items, List<(SchemeCatalog, string)> hits)
		{
			foreach (var tlv in items)
			{
				if (tlv.Tag == "4F" || tlv.Tag == "84")
				{
					var s = Catalog.FindByAid(tlv.RawValue);
					if (s != null) hits.Add((s, tlv.Tag));
				}
				if (tlv.Children.Count > 0) CollectAidHits(tlv.Children, hits);
			}
		}

		// Second pass: names and decoded values with the selected scheme.
		private void ApplyScheme(List<TlvData> items)
		{
			foreach (var tlv in items)
			{
				// 9F26 keeps its fixed label (the node carries a raw block,
				// not a BER value).
				if (tlv.NotTlv) continue;   // keeps its "not TLV" label and raw value
				if (tlv.Tag != "9F26")
					tlv.TagName = Catalog.ResolveName(tlv.Tag, Scheme);

				tlv.Value = tlv.Tag == "9F26" || tlv.Tag == "9F4B"
					|| Array.Exists(SpecialDGIs, s => s == tlv.Tag)
					? tlv.RawValue
					: EnrichValue(tlv.Tag, tlv.RawValue);

				if (tlv.Children.Count > 0) ApplyScheme(tlv.Children);
			}
		}

		// ── PRIVATE: PARSE WITHOUT NAMES / DECODING ──────────────────────
		private List<TlvData> ParseRaw(string emvData)
		{
			var result = new List<TlvData>();
			if (string.IsNullOrWhiteSpace(emvData))
				return result;

			int recordIndex = 0;   // one per DGI record, across all sections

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
					int dgiLength;
					if (isSpecialDGI)
					{
						dgiLength = HexToIntOrMinusOne(tlvData, 0, 2);
						tlvData = section;
					}
					else if (tlvData.StartsWith("81"))
					{
						dgiLength = HexToIntOrMinusOne(tlvData, 2, 2);
						tlvData = tlvData.Substring(4);
					}
					else if (tlvData.StartsWith("8200"))
					{
						dgiLength = HexToIntOrMinusOne(tlvData, 2, 4);
						tlvData = tlvData.Substring(6);
					}
					else
					{
						dgiLength = HexToIntOrMinusOne(tlvData, 0, 2);
						tlvData = tlvData.Substring(2);
					}

					// Pass sectionName so TlvData.Section is set correctly. A DGI that does
					// not parse as TLV (proprietary or encrypted content) is kept as one raw
					// block instead of stopping the whole parse.
					List<TlvData> tlvList;
					try { tlvList = ParseTlv(tlvData, dgi, sectionName, depth: 0); }
					catch (ArgumentException ex)
					{
						RawDgis.Add($"DGI {dgi}: {ex.Message}");
						tlvList = new List<TlvData>
						{
							new TlvData
							{
								Tag = dgi, TagName = $"DGI {dgi} (not TLV: shown as raw data)", Length = tlvData.Length / 2,
								Value = tlvData, RawValue = tlvData, Dgi = dgi, Section = sectionName, Depth = 0, NotTlv = true
							}
						};
					}

					// Stamp the record header info on this DGI's root nodes.
					recordIndex++;
					foreach (var root in tlvList)
					{
						root.DgiLength = dgiLength;
						root.RecordIndex = recordIndex;
					}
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
					TagName = dgi,
					Length = len,
					Value = val,
					RawValue = val,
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

				// ── Legacy special cases for 9F26 / 9F4B ─────────────────
				// Kept for the perso dumps they were written for, but only when the
				// data does not read as a normal TLV: a GENERATE AC or GPO response
				// carries 9F26 08 <AC> and 9F4B <len> <signature> as standard BER-TLV.
				bool standardTlvFits = false;
				if (tag == "9F26" || tag == "9F4B")
				{
					int peek = index;
					try { int len = ReadLength(data, ref peek, dgi, tag); standardTlvFits = len >= 0 && peek + len * 2 <= data.Length && !(tag == "9F26" && len != 8); }
					catch { standardTlvFits = false; }
				}
				// In perso data 9F26089F27019F3602 is one 9-byte value with no tags inside
				// (it is never a cryptogram followed by tags): always the block below.
				if (tag == "9F26" && string.Compare(data, index, "089F27019F3602", 0, 14, StringComparison.OrdinalIgnoreCase) == 0)
					standardTlvFits = false;
				if (tag == "9F26" && !standardTlvFits)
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
						RawValue = block,
						Dgi = dgi,
						Section = section,
						Depth = depth
					});
					continue;
				}

				if (tag == "9F4B" && !standardTlvFits)
				{
					if (index + 4 > data.Length) break;

					string val = data.Substring(index, 4);
					index += 4;

					tlvList.Add(new TlvData
					{
						Tag = tag,
						TagName = tag,
						Length = 2,
						Value = val,
						RawValue = val,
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

				// ── Build node (name + decoding applied in ApplyScheme) ──
				var tlv = new TlvData
				{
					Tag = tag,
					TagName = tag,
					Length = length,
					Value = value,
					RawValue = value,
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

		// ── Cardholder name (5F20): SURNAME/FIRST NAME, exactly one slash ─────
		private string EnrichCardholderName(string value)
		{
			string name = HexToAscii(value);
			int slashes = name.Count(c => c == '/');
			string state = slashes == 0 ? "Invalid: slash (/) missing between surname and first name"
				: slashes > 1 ? $"Invalid: multiple slashes ({slashes}); exactly one separates surname and first name"
				: "Name format OK";
			return $"{value}  -->  {name.TrimEnd()} [{state}]";
		}

		// ── Service code (5F30, and inside track 2): ISO/IEC 7813 ─────────────
		// Digit 1: interchange and technology; digit 2: authorisation
		// processing; digit 3: allowed services and PIN requirement.
		private string EnrichServiceCode(string value)
		{
			string svc = value.Length >= 3 ? value.Substring(value.Length - 3) : value;   // n3 in 2 bytes: 0226 → 226
			if (svc.Length != 3 || !svc.All(char.IsDigit)) return $"{value}  -->  [Invalid Service Code]";
			return $"{value}  -->  {svc}: {ServiceCodeText(svc)}";
		}

		public static string ServiceCodeText(string svc)
		{
			if (svc.Length != 3 || !svc.All(char.IsDigit)) return "invalid service code";
			string d1 = svc[0] switch
			{
				'1' => "international interchange",
				'2' => "international interchange, use the chip where possible",
				'5' => "national interchange only",
				'6' => "national interchange only, use the chip where possible",
				'7' => "no interchange except by bilateral agreement (private)",
				'9' => "test card",
				_ => $"digit 1 '{svc[0]}' reserved"
			};
			string d2 = svc[1] switch
			{
				'0' => "normal authorisation",
				'2' => "authorise online with the issuer",
				'4' => "authorise online with the issuer, except under bilateral agreement",
				_ => $"digit 2 '{svc[1]}' reserved"
			};
			string d3 = svc[2] switch
			{
				'0' => "no restrictions, PIN required",
				'1' => "no restrictions",
				'2' => "goods and services only (no cash)",
				'3' => "ATM only, PIN required",
				'4' => "cash only",
				'5' => "goods and services only (no cash), PIN required",
				'6' => "no restrictions, PIN if a PIN pad is present",
				'7' => "goods and services only (no cash), PIN if a PIN pad is present",
				_ => $"digit 3 '{svc[2]}' reserved"
			};
			return $"{d1}; {d2}; {d3}";
		}

		// ── PRIVATE: ENRICH VALUE ─────────────────────────────────────────
		private string EnrichValue(string tag, string value)
		{
			string tagUp = tag.Trim().ToUpper();
			TagKind kind = ResolveKind(tagUp);

			if (tagUp == "5F20")
				return EnrichCardholderName(value);

			if (tagUp == "5F30")
				return EnrichServiceCode(value);

			if (kind == TagKind.Ascii)
				return $"{value}  -->  {HexToAscii(value)}";

			if (kind == TagKind.Date)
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

			if (tagUp == "9F0D" || tagUp == "9F0E" || tagUp == "9F0F")
				return EnrichIac(tagUp, value);

			// Tag 94, plus any scheme tag the catalogue marks as an AFL
			// (e.g. Maal D8, MasterCard D9 for the contactless interface).
			if (tagUp == "94" || kind == TagKind.Afl)
				return EnrichAfl(value);

			if (kind == TagKind.Country)
				return EnrichCountry(value);

			if (kind == TagKind.Currency)
				return EnrichCurrency(value);

			if (tagUp == "5F56")
				return EnrichCountryAlpha3(value);

			if (kind == TagKind.Pan)
			{
				string pan = StripFPadding(value);
				string state = PanState(pan);
				string formatted = FormatPan(pan);
				return $"{value}  -->  {formatted} [{state}]";
			}
			return value;
		}

		// ── PRIVATE: TRACK 2 EQUIVALENT DATA (TAG 57) ─────────────────────
		// ISO 7813: PAN + separator ('D') + Expiry (YYMM) + Service Code (3)
		// + discretionary data (+ 'F' padding to an even length). The layout
		// of the discretionary data is the issuer's (PVKI, PVV, CVC/iCVV at a
		// profile-specific offset), so it is shown whole and not interpreted.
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
			string disc = rest.Substring(7).TrimEnd('F');
			string padding = rest.Substring(7 + disc.Length);

			var sb = new StringBuilder();
			sb.Append($"PAN: {FormatPan(pan)}");
			sb.Append(", Separator: D");
			sb.Append($", Expiry: {mm}/{yy} (MM/YY)");
			sb.Append($", Service Code: {svc} ({ServiceCodeText(svc)})");
			sb.Append($", Discretionary Data: {(disc.Length > 0 ? disc : "none")}");
			if (padding.Length > 0) sb.Append($", Padding: {padding}");

			int month = int.Parse(mm);
			string state = pan.All(c => c == '0') ? PanState(pan)   // all zeros: say so before the zero month
				: month < 1 || month > 12 ? "Invalid Expiry"
				: PanState(pan);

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

		// ── PRIVATE: ISSUER ACTION CODES (TAGS 9F0D / 9F0E / 9F0F) ────────
		// Each IAC is a 5-byte mask over the Terminal Verification Results
		// (TVR) bits, EMV Book 3 Annex C5. The terminal ANDs the TVR with the
		// IAC; any matching bit triggers the action that the tag stands for:
		//   9F0E Denial  → decline offline (AAC)
		//   9F0F Online  → send the transaction online (ARQC)
		//   9F0D Default → decline when online was required but unavailable
		private static readonly string[][] TvrBitNames =
		{
			new[] // byte 1, bit 8 → bit 1
			{
				"Offline data authentication not performed",
				"SDA failed",
				"ICC data missing",
				"Card on terminal exception file",
				"DDA failed",
				"CDA failed",
				"SDA selected",
				null
			},
			new[] // byte 2
			{
				"ICC and terminal have different application versions",
				"Expired application",
				"Application not yet effective",
				"Requested service not allowed for card product",
				"New card",
				null, null, null
			},
			new[] // byte 3
			{
				"Cardholder verification not successful",
				"Unrecognised CVM",
				"PIN Try Limit exceeded",
				"PIN entry required and PIN pad not present or not working",
				"PIN entry required, PIN pad present, but PIN not entered",
				"Online PIN entered",
				null, null
			},
			new[] // byte 4
			{
				"Transaction exceeds floor limit",
				"Lower consecutive offline limit exceeded",
				"Upper consecutive offline limit exceeded",
				"Transaction selected randomly for online processing",
				"Merchant forced transaction online",
				null, null, null
			},
			new[] // byte 5
			{
				"Default TDOL used",
				"Issuer authentication failed",
				"Script processing failed before final GENERATE AC",
				"Script processing failed after final GENERATE AC",
				null, null, null, null
			}
		};

		private string EnrichIac(string tagUp, string value)
		{
			string v = value.Trim().ToUpper();

			if (v.Length != 10 || !IsValidHex(v))
				return $"{value}  -->  [Invalid IAC]";

			string action = tagUp == "9F0E" ? "Decline offline if"
						  : tagUp == "9F0F" ? "Go online if"
						  : "Decline when unable to go online if";

			var f = new List<string>();
			for (int b = 0; b < 5; b++)
			{
				int octet = Convert.ToInt32(v.Substring(b * 2, 2), 16);
				for (int bit = 7; bit >= 0; bit--)
				{
					if ((octet & (1 << bit)) == 0) continue;
					string name = TvrBitNames[b][7 - bit];
					f.Add(name ?? $"RFU (byte {b + 1} bit {bit + 1})");
				}
			}

			return f.Count > 0
				? $"{value}  -->  {action}: " + string.Join(" | ", f)
				: $"{value}  -->  No conditions set";
		}

		// ── PRIVATE: APPLICATION FILE LOCATOR (TAG 94) ────────────────────
		// EMV Book 3 §10.2. A list of 4-byte entries telling the terminal which
		// records to read:
		//   byte 1  SFI in the top 5 bits (low 3 bits must be 0)
		//   byte 2  first record number
		//   byte 3  last record number
		//   byte 4  how many records, counted from the first, are part of the
		//           data signed for offline data authentication (SDA/DDA/CDA)
		// Each record maps to a perso DGI of SFI || record number (EMV CPS),
		// so the DGI is shown too: it is what appears elsewhere in this output.
		private string EnrichAfl(string value)
		{
			string v = value.Trim().ToUpper();

			// Maal personalises each AFL entry with a fifth byte, 80, after the
			// four EMV bytes (08010201 80 18020500 80): valid for Maal.
			bool maal5 = string.Equals(Scheme?.Name, "Maal", StringComparison.OrdinalIgnoreCase)
				&& v.Length > 0 && v.Length % 10 == 0 && IsValidHex(v)
				&& Enumerable.Range(0, v.Length / 10).All(k => v.Substring(k * 10 + 8, 2) == "80");
			int step = maal5 ? 10 : 8;

			if (v.Length == 0 || v.Length % step != 0 || !IsValidHex(v))
				return $"{value}  -->  [Invalid AFL]";

			var entries = new List<string>();
			for (int i = 0; i < v.Length; i += step)
			{
				int b1    = Convert.ToInt32(v.Substring(i, 2), 16);
				int first = Convert.ToInt32(v.Substring(i + 2, 2), 16);
				int last  = Convert.ToInt32(v.Substring(i + 4, 2), 16);
				int oda   = Convert.ToInt32(v.Substring(i + 6, 2), 16);
				int sfi   = b1 >> 3;

				bool ok = (b1 & 0x07) == 0 && sfi >= 1 && sfi <= 30
					   && first >= 1 && last >= first && oda <= last - first + 1;
				if (!ok)
					return $"{value}  -->  entry {i / step + 1} ({v.Substring(i, step)}) is malformed [Invalid AFL]";

				string records = first == last
					? $"record {first} (DGI {sfi:X2}{first:X2})"
					: $"records {first}-{last} (DGI {sfi:X2}{first:X2}-{sfi:X2}{last:X2})";

				string signed = oda == 0 ? "none signed"
							  : oda == last - first + 1 ? (oda == 1 ? "signed for offline auth" : "all signed for offline auth")
							  : $"first {oda} signed for offline auth";

				entries.Add($"SFI {sfi}: {records}, {signed}" + (maal5 ? " (Maal flag 80)" : ""));
			}

			return $"{value}  -->  " + string.Join(" | ", entries);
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
				|| status.IndexOf("Not Active", StringComparison.OrdinalIgnoreCase) >= 0
				|| status.IndexOf("Issue", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		// The row's own state (the last [..] after "-->") names a failure.
		public bool RowFails(string? value)
		{
			if (string.IsNullOrEmpty(value)) return false;
			int arrow = value.IndexOf("-->", StringComparison.Ordinal);
			if (arrow < 0) return false;
			string decoded = value.Substring(arrow);
			int b = decoded.LastIndexOf('['), e = decoded.LastIndexOf(']');
			return b >= 0 && e > b && IsValidationFailure(decoded.Substring(b, e - b + 1));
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

		// ── PRIVATE: SAFE HEX SLICE → INT (for the DGI length header) ─────
		private int HexToIntOrMinusOne(string data, int start, int count)
		{
			if (data == null || start + count > data.Length) return -1;
			string slice = data.Substring(start, count);
			if (!IsValidHex(slice)) return -1;
			try { return Convert.ToInt32(slice, 16); }
			catch { return -1; }
		}

		// "34" for one-byte lengths, "0134" style for longer ones.
		private static string FormatDgiLength(int length) =>
			length < 0 ? "??" : length <= 0xFF ? length.ToString("X2") : length.ToString("X4");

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
			int lastRecord = -1;

			void WriteNode(TlvData tlv)
			{
				if (tlv.Section != lastSection)
				{
					if (lastSection != null) sb.AppendLine();
					sb.AppendLine(tlv.Section);
					lastSection = tlv.Section;
				}

				// One header line per DGI record, then its tags one tab deeper.
				if (tlv.Depth == 0 && tlv.RecordIndex != lastRecord)
				{
					sb.AppendLine($"DGI: {tlv.Dgi}, Length: {FormatDgiLength(tlv.DgiLength)}");
					lastRecord = tlv.RecordIndex;
				}

				string indent = new string('\t', tlv.Depth + 1);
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

			var certs = CaLookup == null ? new List<CertificateBreakdown.Line>() : CertificateBreakdown.Build(rootItems, Scheme, CaLookup);
			if (certs.Count > 0) sb.AppendLine().AppendLine(CertificateBreakdown.Text(certs));

			return sb.ToString();
		}

		// ── PUBLIC: FORMAT OUTPUT (colored RichTextBox) ───────────────────
		public void FormatOutputColored(RichTextBox rtb, List<TlvData> rootItems)
		{
			rtb.Clear();
			rtb.SuspendLayout();

			// Syntax palette. Two sets: the dark one is lightened and desaturated
			// so the hex stays legible on the dark surface.
			bool dark = Theme.IsDark;
			Color colSection = dark ? Color.FromArgb(109, 166, 240) : Color.FromArgb(58, 120, 210);   // section header
			Color colDgi     = dark ? Color.FromArgb(197, 143, 226) : Color.FromArgb(148, 0, 211);    // DGI label
			Color colTag     = dark ? Color.FromArgb(226, 161, 90)  : Color.FromArgb(180, 80, 0);     // tag hex
			Color colTagName = dark ? Color.FromArgb(122, 197, 138) : Color.FromArgb(0, 100, 0);      // tag name
			Color colLength  = dark ? Color.FromArgb(160, 148, 226) : Color.FromArgb(100, 80, 180);   // length
			Color colValue   = dark ? Color.FromArgb(240, 145, 104) : Color.FromArgb(255, 69, 0);     // hex value
			Color colDecoded = dark ? Color.FromArgb(232, 128, 126) : Color.FromArgb(160, 30, 30);    // --> decoded
			Color colDefault = Theme.P.Ink;
			Color columnDgi  = dark ? Color.FromArgb(232, 143, 93)  : Color.FromArgb(211, 84, 0);     // DGI hex
			Color colSuccess = Theme.Bar(Theme.Status.Pass);
			Color colFailure = Theme.Bar(Theme.Status.Fail);
			Color colFailRow = Theme.Bg(Theme.Status.Fail);   // background of a whole failed row

			string lastSection = null;
			int lastRecord = -1;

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

				// One header line per DGI record, then its tags one tab deeper.
				if (tlv.Depth == 0 && tlv.RecordIndex != lastRecord)
				{
					Append("DGI: ", colDgi, bold: true);
					Append(tlv.Dgi, columnDgi, bold: true);
					Append(", Length: ", colDgi, bold: true);
					Append(FormatDgiLength(tlv.DgiLength), colLength, bold: true);
					Append(Environment.NewLine, colDefault);
					lastRecord = tlv.RecordIndex;
				}

				string indent = new string('\t', tlv.Depth + 1);
				string len = tlv.Length.ToString("X2");
				int lineStart = rtb.TextLength;   // a failed line is highlighted whole, below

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

				// A row whose state names a failure is shaded across its whole width.
				if (RowFails(tlv.Value))
				{
					rtb.SelectionStart = lineStart;
					rtb.SelectionLength = rtb.TextLength - lineStart;
					rtb.SelectionBackColor = colFailRow;
					rtb.SelectionLength = 0;
				}
				Append(Environment.NewLine, colDefault);
				rtb.SelectionStart = rtb.TextLength;
				rtb.SelectionBackColor = rtb.BackColor;

				foreach (var child in tlv.Children)
					WriteNode(child);
			}

			foreach (var item in rootItems)
				WriteNode(item);

			// Issuer and ICC certificates, field by field, after the tags.
			var certs = CaLookup == null ? new List<CertificateBreakdown.Line>() : CertificateBreakdown.Build(rootItems, Scheme, CaLookup);
			if (certs.Count > 0) Append(Environment.NewLine, colDefault);
			foreach (var l in certs)
			{
				int start = rtb.TextLength;
				switch (l.Kind)
				{
					case CertificateBreakdown.Kind.Rule: Append(l.Label, colSection); break;
					case CertificateBreakdown.Kind.Section: Append(l.Label, colSection, bold: true); break;
					case CertificateBreakdown.Kind.Value: Append(l.Label + l.Value, colValue, bold: true); break;
					case CertificateBreakdown.Kind.Ok: Append(l.Label, colSuccess, bold: true); break;
					case CertificateBreakdown.Kind.Fail: Append(l.Label, colFailure, bold: true); break;
					default:
						Append(l.Label, l.Kind == CertificateBreakdown.Kind.Field ? colTagName : colDgi, bold: true);
						if (l.Value.Length > 0) Append(" " + l.Value, colValue, bold: true);
						break;
				}
				if (l.Kind == CertificateBreakdown.Kind.Fail)
				{
					rtb.SelectionStart = start; rtb.SelectionLength = rtb.TextLength - start;
					rtb.SelectionBackColor = colFailRow; rtb.SelectionLength = 0;
				}
				Append(Environment.NewLine, colDefault);
				rtb.SelectionStart = rtb.TextLength;
				rtb.SelectionBackColor = rtb.BackColor;
			}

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
		// Uses the scheme from the most recent parse (or ForcedSchemeName).
		public string GetTagName(string tag) => Catalog.ResolveName(tag, Scheme);

		// (RID, CA index) → CA public key, for the issuer / ICC certificate breakdown
		// printed after the tags. Null: no breakdown.
		public Func<string, string, RsaPublicKey?>? CaLookup { get; set; }

		// A PAN of zeros passes the Luhn sum (0 is a multiple of 10) but is no PAN:
		// it is an unpersonalised value.
		private string PanState(string pan) =>
			pan.Length > 0 && pan.All(c => c == '0') ? "Invalid PAN: all zeros (not personalised)"
			: LuhnCheck(pan) ? "PAN Verified" : "Invalid PAN";

		// For other views (the ALU Viewer): the value text exactly as the Parser
		// prints it ("hex  -->  decoded [state]"), with the scheme they chose.
		public string Describe(string tag, string value) => EnrichValue(tag, value);
		public void UseScheme(SchemeCatalog? scheme) => Scheme = scheme!;
		public string PanText(string pan) => FormatPan(pan);
		public bool IsFailureState(string status) => IsValidationFailure(status);

		// ── PRIVATE: DECODING KIND FOR A TAG ──────────────────────────────
		// Catalogue entry wins. Tags absent from every catalogue fall back to
		// the legacy EmvTagConfig.json lists, but only for non-proprietary
		// tags: a private-class tag (C0–FF, DFxx) must never be decoded on
		// another scheme's assumption.
		private TagKind ResolveKind(string tagUp)
		{
			var entry = Catalog.Resolve(tagUp, Scheme);
			if (entry != null) return entry.Kind;

			if (TagCatalog.IsPrivateClassTag(tagUp)) return TagKind.Binary;

			var cfg = EmvTagConfig.Current;
			if (cfg.AsciiTags.Contains(tagUp)) return TagKind.Ascii;
			if (cfg.DateTags.Contains(tagUp)) return TagKind.Date;
			if (cfg.PanTags.Contains(tagUp)) return TagKind.Pan;
			if (cfg.CountryTags.Contains(tagUp)) return TagKind.Country;
			if (cfg.CurrencyTags.Contains(tagUp)) return TagKind.Currency;
			return TagKind.Binary;
		}

	}
}